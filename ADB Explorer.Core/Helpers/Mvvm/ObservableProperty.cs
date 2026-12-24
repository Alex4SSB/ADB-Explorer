namespace ADB_Explorer.Helpers;

public class PropertyChangedEventArgs<T> : EventArgs
{
    public T OldValue { get; set; } = default!;
    public T NewValue { get; set; } = default!;
}

/// <summary>A value that reports its changes, both with the old and new value and to bindings on <see cref="Value"/>.</summary>
public class ObservableProperty<T> : INotifyPropertyChanged
{
    public event EventHandler<PropertyChangedEventArgs<T>>? PropertyChanged;

    private PropertyChangedEventHandler? _bindingChanged;

    event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
    {
        add => _bindingChanged += value;
        remove => _bindingChanged -= value;
    }

    private T _value = default!;
    public T Value
    {
        get => _value;
        set
        {
            if (Equals(_value, value))
                return;

            PropertyChangedEventArgs<T> args = new()
            {
                OldValue = _value,
                NewValue = value
            };

            _value = value;
            PropertyChanged?.Invoke(this, args);
            _bindingChanged?.Invoke(this, new(nameof(Value)));
        }
    }

    public static implicit operator T(ObservableProperty<T> p) => p.Value;
}
