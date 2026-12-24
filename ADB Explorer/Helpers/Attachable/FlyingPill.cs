using System.Windows.Documents;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Wpf.Ui.Controls;
using TreeViewItem = System.Windows.Controls.TreeViewItem;

namespace ADB_Explorer.Helpers;

/// <summary>One selection pill for a list, tree or navigation pane, flying between items as WinUI 3's, in place
/// of the <c>ActiveRectangle</c> pill each item's template draws, which only appears and disappears.</summary>
public static class FlyingPill
{
    private const string IndicatorName = "ActiveRectangle";

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(FlyingPill), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(FrameworkElement element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(FrameworkElement element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static readonly DependencyProperty AdornerProperty =
        DependencyProperty.RegisterAttached("Adorner", typeof(PillAdorner), typeof(FlyingPill));

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host || e.NewValue is not true)
            return;

        // A page navigated away from and back unloads and reloads: the pill leaves and rejoins its adorner layer
        host.Loaded += (_, _) => Attach(host);
        host.Unloaded += (_, _) => Detach(host);
        if (host.IsLoaded)
            Attach(host);
    }

    private static void Attach(FrameworkElement host)
    {
        if (host.GetValue(AdornerProperty) is PillAdorner || AdornerLayer.GetAdornerLayer(host) is not { } layer)
            return;

        var adorner = new PillAdorner(host);
        layer.Add(adorner);
        host.SetValue(AdornerProperty, adorner);
    }

    private static void Detach(FrameworkElement host)
    {
        if (host.GetValue(AdornerProperty) is not PillAdorner adorner)
            return;

        adorner.Release();
        (VisualTreeHelper.GetParent(adorner) as AdornerLayer)?.Remove(adorner);
        host.ClearValue(AdornerProperty);
    }

    private sealed class PillAdorner : Adorner
    {
        public static readonly DependencyProperty TopProperty =
            DependencyProperty.Register(nameof(Top), typeof(double), typeof(PillAdorner),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty BottomProperty =
            DependencyProperty.Register(nameof(Bottom), typeof(double), typeof(PillAdorner),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty PillOpacityProperty =
            DependencyProperty.Register(nameof(PillOpacity), typeof(double), typeof(PillAdorner),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        // WinUI 3's NavigationView (PlayIndicatorAnimations): the leading edge stretches in a third, the other follows
        private static readonly TimeSpan StretchTime = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan FlightTime = TimeSpan.FromMilliseconds(600);
        private static readonly KeySpline StretchSpline = new(0.9, 0.1, 1.0, 0.2);
        private static readonly KeySpline ShrinkSpline = new(0.1, 0.9, 0.2, 1.0);
        private static readonly Duration FadeDuration = TimeSpan.FromMilliseconds(150);

        private readonly FrameworkElement _host;
        private readonly EventHandler _onLayoutUpdated;
        private Rectangle? _target;
        private bool _updateQueued;
        private double? _flyingTo;
        private double? _opacityTo;
        private double _left;
        private Size _size = new(3, 16);
        private Brush? _fill;

        public PillAdorner(FrameworkElement host) : base(host)
        {
            _host = host;
            IsHitTestVisible = false;

            // WPF keeps LayoutUpdated handlers weakly: this field keeps it alive
            _onLayoutUpdated = (_, _) => QueueUpdate();
            host.LayoutUpdated += _onLayoutUpdated;
        }

        public double Top
        {
            get => (double)GetValue(TopProperty);
            set => SetValue(TopProperty, value);
        }

        public void Release() => _host.LayoutUpdated -= _onLayoutUpdated;

        public double Bottom
        {
            get => (double)GetValue(BottomProperty);
            set => SetValue(BottomProperty, value);
        }

        public double PillOpacity
        {
            get => (double)GetValue(PillOpacityProperty);
            set => SetValue(PillOpacityProperty, value);
        }

        // Layout passes come in bursts; one look after them is enough
        public void QueueUpdate()
        {
            if (_updateQueued)
                return;

            _updateQueued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _updateQueued = false;
                Update();
            }, DispatcherPriority.Background);
        }

        private void Update()
        {
            var indicators = Indicators().ToList();

            // The items' own pills stay hidden: a local value outranks their templates' triggers
            foreach (var indicator in indicators)
            {
                indicator.Opacity = 0;
            }

            // Two can be active for a moment (a page left for a device's tree item): the newly active one wins
            Rectangle? target = null;
            double top = 0, left = 0;
            foreach (var candidate in indicators.Where(IsActive))
            {
                if (!TryPlace(candidate, out var candidateTop, out var candidateLeft))
                    continue;

                if (target is not null && ReferenceEquals(candidate, _target))
                    continue;

                target = candidate;
                top = candidateTop;
                left = candidateLeft;
            }

            if (target is null)
            {
                FadeTo(0);
                return;
            }

            var size = Anchor(target).Size;

            // Redrawing runs a layout pass, which ends up here again: with nothing changed, that would never stop
            var isChanged = _left != left || _size != size || !ReferenceEquals(_fill, target.Fill);
            _left = left;
            _size = size;
            _fill = target.Fill;

            // Scrolling or resizing moves the same item: the pill follows it without flying
            var fly = _target is not null && !ReferenceEquals(target, _target) && SystemParameters.ClientAreaAnimation;
            _target = target;

            if (fly)
                Fly(top, top + _size.Height);
            else if (_flyingTo != top)
            {
                // Layout passes during a flight to the same item leave it running
                _flyingTo = null;
                Set(TopProperty, top);
                Set(BottomProperty, top + _size.Height);
            }

            FadeTo(1);
            if (isChanged)
                InvalidateVisual();
        }

        private IEnumerable<Rectangle> Indicators()
        {
            var pending = new Stack<DependencyObject>([_host]);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (current is Rectangle { Name: IndicatorName } indicator)
                    yield return indicator;

                for (var i = VisualTreeHelper.GetChildrenCount(current) - 1; i >= 0; i--)
                {
                    pending.Push(VisualTreeHelper.GetChild(current, i));
                }
            }
        }

        /// <summary>A navigation item shows its pill by opacity, the others by visibility.</summary>
        private static bool IsActive(Rectangle indicator)
        {
            if (indicator.TemplatedParent is NavigationViewItem item)
                return item.IsActive && item.IsVisible;

            // A selected tree item inside a collapsed one is still the selection: its visible ancestor shows the pill
            if (indicator.TemplatedParent is TreeViewItem treeItem)
                return treeItem.IsSelected && (treeItem.IsVisible || VisibleAncestor(treeItem) is not null);

            return indicator.IsVisible;
        }

        private static TreeViewItem? VisibleAncestor(TreeViewItem item)
        {
            for (var parent = ItemsControl.ItemsControlFromItemContainer(item) as TreeViewItem; parent is not null; parent = ItemsControl.ItemsControlFromItemContainer(parent) as TreeViewItem)
            {
                if (parent.IsVisible)
                    return parent;
            }

            return null;
        }

        /// <summary>The element the pill sits on and its size: the indicator, or the header row of a collapsed item's visible ancestor.</summary>
        private static (FrameworkElement Anchor, Size Size) Anchor(Rectangle indicator)
        {
            var size = new Size(double.IsNaN(indicator.Width) ? indicator.ActualWidth : indicator.Width,
                double.IsNaN(indicator.Height) ? indicator.ActualHeight : indicator.Height);

            if (indicator.IsVisible || indicator.TemplatedParent is not TreeViewItem item
                || VisibleAncestor(item) is not { } ancestor || ancestor.Template?.FindName("Border", ancestor) is not FrameworkElement header)
                return (indicator, size);

            return (header, size);
        }

        private bool TryPlace(Rectangle indicator, out double top, out double left)
        {
            top = left = 0;
            var (anchor, size) = Anchor(indicator);
            if (anchor.ActualHeight <= 0 || size.Height <= 0 || !anchor.IsDescendantOf(_host))
                return false;

            // An item scrolled out of its list's view has no pill to show
            for (var parent = VisualTreeHelper.GetParent(anchor); parent is not null && !ReferenceEquals(parent, _host); parent = VisualTreeHelper.GetParent(parent))
            {
                // A clipping ancestor (a closed drawer, a scrolled list) that doesn't show the item hides its pill
                if (parent is UIElement { ClipToBounds: true } clip && parent is not ScrollViewer)
                {
                    var clipped = anchor.TransformToAncestor(clip).TransformBounds(new Rect(anchor.RenderSize));
                    if (!clipped.IntersectsWith(new Rect(clip.RenderSize)) || clip.RenderSize.Height <= 0)
                        return false;
                }

                if (parent is not ScrollViewer viewer)
                    continue;

                var bounds = anchor.TransformToAncestor(viewer).TransformBounds(new Rect(anchor.RenderSize));
                // ViewportHeight counts items in a list scrolled by item, so compare with the viewer's own height
                if (bounds.Bottom <= 0 || bounds.Top >= viewer.ActualHeight)
                    return false;
            }

            // Centered on its anchor, as the indicator is on its row
            var origin = anchor.TransformToAncestor(_host).Transform(new Point(0, 0));
            top = origin.Y + (anchor.ActualHeight - size.Height) / 2;
            left = origin.X;

            return true;
        }

        // Layout passes come many times a second: restarting the fade each time would keep it creeping
        private void FadeTo(double opacity)
        {
            if (_opacityTo == opacity)
                return;

            _opacityTo = opacity;
            Animate(PillOpacityProperty, opacity, FadeDuration);
        }

        private void Animate(DependencyProperty property, double to, Duration duration)
        {
            if (!SystemParameters.ClientAreaAnimation)
            {
                Set(property, to);
                return;
            }

            var animation = new DoubleAnimation(to, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            };
            BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
        }

        private void Fly(double top, double bottom)
        {
            _flyingTo = top;
            var down = top > Top;
            var lead = down ? BottomProperty : TopProperty;
            var trail = down ? TopProperty : BottomProperty;
            var leadTo = down ? bottom : top;
            var trailTo = down ? top : bottom;

            // Both start where they are now, even mid-flight: the base values below are already the ends
            var leadAnimation = new DoubleAnimationUsingKeyFrames { Duration = FlightTime, FillBehavior = FillBehavior.Stop };
            leadAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame((double)GetValue(lead), TimeSpan.Zero));
            leadAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(leadTo, StretchTime, StretchSpline));
            leadAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(leadTo, FlightTime));

            var trailFrom = (double)GetValue(trail);
            var trailAnimation = new DoubleAnimationUsingKeyFrames { Duration = FlightTime, FillBehavior = FillBehavior.Stop };
            trailAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(trailFrom, TimeSpan.Zero));
            trailAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(trailFrom, StretchTime));
            trailAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(trailTo, FlightTime, ShrinkSpline));
            trailAnimation.Completed += (_, _) =>
            {
                if (_flyingTo == top)
                    _flyingTo = null;
            };

            // The base values are the ends, so the pill rests there when the animations stop
            SetValue(lead, leadTo);
            SetValue(trail, trailTo);
            BeginAnimation(lead, leadAnimation, HandoffBehavior.SnapshotAndReplace);
            BeginAnimation(trail, trailAnimation, HandoffBehavior.SnapshotAndReplace);
        }

        private void Set(DependencyProperty property, double value)
        {
            BeginAnimation(property, null);
            SetValue(property, value);
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (_fill is null || PillOpacity <= 0)
                return;

            // Only inside the host: a pill flying past rows scrolled out of view stays hidden with them
            drawingContext.PushClip(new RectangleGeometry(new Rect(_host.RenderSize)));
            drawingContext.PushOpacity(PillOpacity);
            var radius = Math.Min(2, _size.Width / 2);
            drawingContext.DrawRoundedRectangle(_fill, null, new Rect(new Point(_left, Top), new Size(_size.Width, Math.Max(0, Bottom - Top))), radius, radius);
            drawingContext.Pop();
            drawingContext.Pop();
        }
    }
}
