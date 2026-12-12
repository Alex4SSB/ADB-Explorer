// Virtual File Data Object library by David Anson
// https://dlaa.me/blog/post/9913083
// Copyright (c) 2009 David Anson, used and modified under the MIT license
// (see licences/VirtualFileDataObject license.txt)

using System.Runtime.InteropServices.ComTypes;
using Vanara.Extensions;
using static ADB_Explorer.Services.FileDescriptor;
using static Vanara.PInvoke.Kernel32;
using static Vanara.PInvoke.Shell32;

namespace ADB_Explorer.Services;

/// <summary>
/// Handles everything related to Shell Drag & Drop (including clipboard) 
/// </summary>
public partial class VirtualFileDataObject : ObservableObject, System.Runtime.InteropServices.ComTypes.IDataObject, IAsyncOperation
{
    public static FileGroup? SelfFileGroup { get; private set; }
    public static IEnumerable<FileClass>? SelfFiles { get; private set; }

    /// <summary>The device <see cref="SelfFiles"/> are on.</summary>
    public static LogicalDeviceViewModel? SelfDevice { get; private set; }
    public bool IsContentIncluded { get; private set; } = true;

    /// <summary>
    /// In-order list of registered data objects.
    /// </summary>
    private readonly List<DataObject> _dataObjects = [];

    /// <summary>
    /// Guards <see cref="_dataObjects"/>: targets read it on COM threads while we fill it in on the UI thread
    /// (e.g. the descriptors, which are prepared once the drag has begun).
    /// </summary>
    private readonly Lock _dataLock = new();

    /// <summary>
    /// Tracks whether an asynchronous operation is ongoing.
    /// </summary>
    private bool _inOperation;

    public DataObjectMethod Method { get; private set; }

    public VirtualFileDataObject(DragDropEffects preferredDropEffect = DragDropEffects.Copy | DragDropEffects.Move, DataObjectMethod method = DataObjectMethod.DragDrop)
    {
        PreferredDropEffect = preferredDropEffect;
        Method = method;
    }

    #region IDataObject Members
    // Explicit interface implementation hides the technical details from users of VirtualFileDataObject.

    /// <summary>
    /// Creates a connection between a data object and an advisory sink.
    /// </summary>
    /// <param name="pFormatetc">A FORMATETC structure that defines the format, target device, aspect, and medium that will be used for future notifications.</param>
    /// <param name="advf">One of the ADVF values that specifies a group of flags for controlling the advisory connection.</param>
    /// <param name="adviseSink">A pointer to the IAdviseSink interface on the advisory sink that will receive the change notification.</param>
    /// <param name="connection">When this method returns, contains a pointer to a DWORD token that identifies this connection.</param>
    /// <returns>HRESULT success code.</returns>
    int System.Runtime.InteropServices.ComTypes.IDataObject.DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection)
    {
        Marshal.ThrowExceptionForHR(HRESULT.OLE_E_ADVISENOTSUPPORTED);
        throw new NotImplementedException();
    }

    /// <summary>
    /// Destroys a notification connection that had been previously established.
    /// </summary>
    /// <param name="connection">A DWORD token that specifies the connection to remove.</param>
    void System.Runtime.InteropServices.ComTypes.IDataObject.DUnadvise(int connection)
    {
        Marshal.ThrowExceptionForHR(HRESULT.OLE_E_ADVISENOTSUPPORTED);
        throw new NotImplementedException();
    }

    /// <summary>
    /// Creates an object that can be used to enumerate the current advisory connections.
    /// </summary>
    /// <param name="enumAdvise">When this method returns, contains an IEnumSTATDATA that receives the interface pointer to the new enumerator object.</param>
    /// <returns>HRESULT success code.</returns>
    int System.Runtime.InteropServices.ComTypes.IDataObject.EnumDAdvise(out IEnumSTATDATA enumAdvise)
    {
        Marshal.ThrowExceptionForHR(HRESULT.OLE_E_ADVISENOTSUPPORTED);
        throw new NotImplementedException();
    }

    /// <summary>
    /// Creates an object for enumerating the FORMATETC structures for a data object.
    /// </summary>
    /// <param name="direction">One of the DATADIR values that specifies the direction of the data.</param>
    /// <returns>IEnumFORMATETC interface.</returns>
    IEnumFORMATETC System.Runtime.InteropServices.ComTypes.IDataObject.EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET)
            throw new NotImplementedException();

        FORMATETC[] formats;
        lock (_dataLock)
            formats = [.. _dataObjects.Select(d => d.FORMATETC)];

        if (0 == formats.Length)
        {
            // Note: SHCreateStdEnumFmtEtc fails for a count of 0; throw helpful exception
            throw new InvalidOperationException("VirtualFileDataObject requires at least one data object to enumerate.");
        }

        // Create enumerator and return it
        var res = SHCreateStdEnumFmtEtc((uint)formats.Length, formats, out var enumerator);
        if (res == HRESULT.S_OK && enumerator is not null)
        {
            return enumerator;
        }

        // Returning null here can cause an AV in the caller; throw instead
        Marshal.ThrowExceptionForHR((int)res);
        throw new NotImplementedException();
    }

    /// <summary>
    /// Provides a standard FORMATETC structure that is logically equivalent to a more complex structure.
    /// </summary>
    /// <param name="formatIn">A pointer to a FORMATETC structure that defines the format, medium, and target device that the caller would like to use to retrieve data in a subsequent call such as GetData.</param>
    /// <param name="formatOut">When this method returns, contains a pointer to a FORMATETC structure that contains the most general information possible for a specific rendering, making it canonically equivalent to formatetIn.</param>
    /// <returns>HRESULT success code.</returns>
    int System.Runtime.InteropServices.ComTypes.IDataObject.GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Obtains data from a source data object.
    /// </summary>
    /// <param name="format">A pointer to a FORMATETC structure that defines the format, medium, and target device to use when passing the data.</param>
    /// <param name="medium">When this method returns, contains a pointer to the STGMEDIUM structure that indicates the storage medium containing the returned data through its tymed member, and the responsibility for releasing the medium through the value of its pUnkForRelease member.</param>
    void System.Runtime.InteropServices.ComTypes.IDataObject.GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        var formatCopy = format;
        medium = new();

        var hr = (HRESULT)((System.Runtime.InteropServices.ComTypes.IDataObject)this).QueryGetData(ref format);

#if !DEPLOY
        AdbDataFormat adbDataFormat = new(formatCopy.cfFormat);

        // Formats we don't hold are polled on every move (e.g. the shell's drag image helper's), so they're not logged
        if (hr != HRESULT.DV_E_FORMATETC)
            DebugLog.PrintLine($"Query: {adbDataFormat.Name}");
#endif

        if (hr == HRESULT.S_OK)
        {
            // Find the best match
            DataObject? dataObject;
            lock (_dataLock)
            {
                dataObject = _dataObjects.FirstOrDefault(d =>
                    d.FORMATETC.cfFormat == formatCopy.cfFormat
                    && 0 != (d.FORMATETC.dwAspect & formatCopy.dwAspect)
                    && 0 != (d.FORMATETC.tymed & formatCopy.tymed)
                    && d.FORMATETC.lindex == formatCopy.lindex);
            }

            if (dataObject is not null)
            {
                if (formatCopy.tymed.HasFlag(TYMED.TYMED_ISTREAM) && !_inOperation && Method is DataObjectMethod.DragDrop)
                {
                    // forbid access to stream before drop operation starts
                    hr = HRESULT.DV_E_FORMATETC;
                }
                else
                {
#if !DEPLOY
                    var index = adbDataFormat == AdbDataFormats.FileContents
                            ? $"[{dataObject.FORMATETC.lindex}]"
                            : "";

                    DebugLog.PrintLine($"Get data: {adbDataFormat.Name}{index} (isUIThread={App.AppDispatcher?.CheckAccess()}, method={Method}, inOperation={_inOperation})");
#endif

                    // Populate the STGMEDIUM
                    medium.tymed = dataObject.FORMATETC.tymed;
                    var result = dataObject.GetData(); // Possible call to user code

                    hr = result.Item2;
                    if (hr == HRESULT.S_OK)
                    {
                        medium.unionmember = result.Item1;
                    }
                }
            }
            else
            {
                // Couldn't find a match
                hr = HRESULT.DV_E_FORMATETC;
            }
        }

        // Not redundant; hr gets updated in the block above
        if (hr == HRESULT.S_OK)
            return;

        // We seem unable to send data to File Explorer in DEBUG, even when not debugging.
        // This might be because of the FileContents data format, which is an async stream
        // compared to all other data formats which are just byte arrays on HGlobal, already populated with the data
        var ex = Marshal.GetExceptionForHR((int)hr);
#if DEBUG
        Trace.WriteLine(ex?.Message);
#else
        throw ex;
#endif
    }

    /// <summary>
    /// Obtains data from a source data object.
    /// </summary>
    /// <param name="format">A pointer to a FORMATETC structure that defines the format, medium, and target device to use when passing the data.</param>
    /// <param name="medium">A STGMEDIUM that defines the storage medium containing the data being transferred.</param>
    void System.Runtime.InteropServices.ComTypes.IDataObject.GetDataHere(ref FORMATETC format, ref STGMEDIUM medium)
    {
        throw new NotImplementedException();
    }
    
    /// <summary>
    /// Determines whether the data object is capable of rendering the data described in the FORMATETC structure.
    /// </summary>
    /// <param name="format">A pointer to a FORMATETC structure that defines the format, medium, and target device to use for the query.</param>
    /// <returns>HRESULT success code.</returns>
    int System.Runtime.InteropServices.ComTypes.IDataObject.QueryGetData(ref FORMATETC format)
    {
        HRESULT GetError(FORMATETC format)
        {
            var formatCopy = format; // Cannot use ref or out parameter inside an anonymous method, lambda expression, or query expression
            FORMATETC[] formatMatches;
            lock (_dataLock)
                formatMatches = [.. _dataObjects.Select(d => d.FORMATETC).Where(f => f.cfFormat == formatCopy.cfFormat)];

            if (!formatMatches.Any())
            {
                return HRESULT.DV_E_FORMATETC;
            }
            var tymedMatches = formatMatches.Where(f => 0 != (f.tymed & formatCopy.tymed));
            if (!tymedMatches.Any())
            {
                return HRESULT.DV_E_TYMED;
            }
            // The shell's drop target may ask with more than one aspect (e.g. content | thumbnail)
            var aspectMatches = tymedMatches.Where(f => 0 != (f.dwAspect & formatCopy.dwAspect));
            if (!aspectMatches.Any())
            {
                return HRESULT.DV_E_DVASPECT;
            }
            return HRESULT.S_OK;
        }

        return (int)GetError(format);
    }

    /// <summary>
    /// Transfers data to the object that implements this method.
    /// </summary>
    /// <param name="formatIn">A FORMATETC structure that defines the format used by the data object when interpreting the data contained in the storage medium.</param>
    /// <param name="medium">A STGMEDIUM structure that defines the storage medium in which the data is being passed.</param>
    /// <param name="release">true to specify that the data object called, which implements SetData, owns the storage medium after the call returns.</param>
    void System.Runtime.InteropServices.ComTypes.IDataObject.SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release)
    {
        AdbDataFormat? format = null;
        byte[]? data = null;
        if (medium.tymed == formatIn.tymed
            && formatIn is {
                dwAspect: DVASPECT.DVASPECT_CONTENT,
                tymed: TYMED.TYMED_HGLOBAL
            })
        {
            // Supported format; capture the data
            var ptr = GlobalLock(medium.unionmember);
            if (IntPtr.Zero != ptr)
            {
                try
                {
                    var length = (int)GlobalSize(ptr);
                    data = new byte[length];
                    Marshal.Copy(ptr, data, 0, length);

                    // Store it in our own format, replacing any earlier value so GetData returns the latest
                    format = new AdbDataFormat(formatIn.cfFormat);
                    UpdateData(format, data);
                }
                finally
                {
                    GlobalUnlock(medium.unionmember);
                }
            }

            // Release memory if we now own it
            if (release)
            {
                Marshal.FreeHGlobal(medium.unionmember);
            }
        }

        // Throw if unhandled
        if (format is null || data is null)
        {
            throw new NotImplementedException();
        }

#if !DEPLOY
        DebugLog.PrintLine($"Set data: {format.Name} ({data.Length} bytes, isUIThread={App.AppDispatcher?.CheckAccess()})");
#endif

        OnTargetDataSet(format, data);
    }

    /// <summary>
    /// Reacts to data a target wrote. It runs inside the target's COM call (e.g. its DragOver, while our UI thread
    /// waits on it), so it only hands work off and never waits.
    /// </summary>
    private void OnTargetDataSet(AdbDataFormat format, byte[] data)
    {
        if (format == AdbDataFormats.DropDescription)
        {
            var description = NativeMethods.DropDescription.FromBytes(data);
#if !DEPLOY
            DebugLog.PrintLine($"  {description}");
#endif
            Data.CopyPaste.PostShellDropDescription(description);
        }
        else if (format == AdbDataFormats.PasteSucceeded)
        {
            // Paste has no EndOperation (drag only). Explorer sets PerformedDropEffect with the applied effect,
            // then PasteSucceeded, whose own value is always None.
            HRESULT completionResult = PerformedDropEffect is DragDropEffects.None
                ? HRESULT.E_CANCELLED
                : HRESULT.S_OK;

#if !DEPLOY
            DebugLog.PrintLine($"PasteSucceeded received. PerformedDropEffect={PerformedDropEffect}, completionResult={completionResult}");
#endif

            RaiseOperationCompleted(completionResult);
        }
    }

#endregion

    public static FORMATETC CreateFormat(AdbDataFormat dataFormat, int index = -1) => new()
    {
        cfFormat = dataFormat,
        ptd = IntPtr.Zero,
        dwAspect = DVASPECT.DVASPECT_CONTENT,
        lindex = index,
        tymed = dataFormat.tymed,
    };

    public void UpdateData(AdbDataFormat dataFormat, IEnumerable<byte> data)
    {
        lock (_dataLock)
        {
            var dataObject = _dataObjects.FirstOrDefault(d => d.FORMATETC.cfFormat == dataFormat);
            if (dataObject is null)
                _dataObjects.Add(CreateDataObject(dataFormat, data));
            else
                dataObject.GetData = CreateDataObject(dataFormat, data).GetData;
        }
    }

    /// <summary>
    /// Provides data for the specified data format (HGLOBAL).
    /// </summary>
    /// <param name="dataFormat">Data format.</param>
    /// <param name="data">Sequence of data.</param>
    public void SetData(AdbDataFormat dataFormat, IEnumerable<byte> data)
    {
        lock (_dataLock)
            _dataObjects.Add(CreateDataObject(dataFormat, data));
    }

    private static DataObject CreateDataObject(AdbDataFormat dataFormat, IEnumerable<byte> data) => new()
    {
        FORMATETC = CreateFormat(dataFormat),
        GetData = () =>
        {
            var dataArray = data.ToArray();
            var ptr = Marshal.AllocHGlobal(dataArray.Length);
            Marshal.Copy(dataArray, 0, ptr, dataArray.Length);
            return (ptr, HRESULT.S_OK);
        },
    };

    public void UpdateData(AdbDataFormat dataFormat, IEnumerable<StreamContents> dataStreams)
    {
        // Built first, so the swap below is atomic and a target never sees the streams missing
        List<DataObject> streams = [.. dataStreams.Select((stream, index) => CreateDataObject(dataFormat, index, stream))];

        lock (_dataLock)
        {
            // Remove all previous streams, then set n CFSTR_FILECONTENTS
            _dataObjects.RemoveAll(d => d.FORMATETC.cfFormat == dataFormat);
            _dataObjects.AddRange(streams);
        }
    }

    /// <summary>
    /// Provides data for the specified data format and index (ISTREAM).
    /// </summary>
    /// <param name="dataFormat">Data format.</param>
    /// <param name="index">Index of data.</param>
    /// <param name="streamData">Action generating the data.</param>
    /// <remarks>
    /// Uses Stream instead of IEnumerable(T) because Stream is more likely
    /// to be natural for the expected scenarios.
    /// </remarks>
    public void SetData(AdbDataFormat dataFormat, int index, StreamContents streamData)
    {
        lock (_dataLock)
            _dataObjects.Add(CreateDataObject(dataFormat, index, streamData));
    }

    private static DataObject CreateDataObject(AdbDataFormat dataFormat, int index, StreamContents streamData) => new()
    {
        FORMATETC = CreateFormat(dataFormat, index),
        GetData = () =>
        {
            var ptr = streamData();
            if (ptr == 0)
                return (IntPtr.Zero, HRESULT.DV_E_FORMATETC);

            return (ptr, HRESULT.S_OK);
        },
    };

    public void SetFileDescriptors(IEnumerable<FileDescriptor> fileDescriptors, bool includeContent = true)
    {
        FileGroup group = new(fileDescriptors);
        SelfFileGroup = group;

        UpdateData(AdbDataFormats.FileDescriptor, group.GroupDescriptorBytes);

        IsContentIncluded = includeContent;
        if (includeContent)
            UpdateData(AdbDataFormats.FileContents, group.DataStreams);
    }

    public void SetAdbDrag(IEnumerable<FileClass> files, LogicalDeviceViewModel device)
    {
        SelfFiles = [.. files];
        SelfDevice = device;
        var adbDrag = NativeMethods.AdbDragList.Create(device, files);
        SetData(AdbDataFormats.AdbDrop, adbDrag.Bytes);
    }

    public void SetFileDrop(params IEnumerable<string> files)
        => SetData(AdbDataFormats.FileDrop, new NativeMethods.CFHDROP(files).Bytes);

    public List<FileSyncOperation> Operations { get; private set; } = [];

    public DragDropKeyStates DragModifiers { get; set; }

    public DragDropEffects CurrentEffect
    {
        get;
        set
        {
            if (FieldHelper.TrySet(ref field, value))
                Data.CopyPaste.CurrentDropEffect = value & ~DragDropEffects.Scroll;
        }
    } = DragDropEffects.None;

    public DragDropEffects? PasteSucceeded
    {
        get => GetDropEffect(AdbDataFormats.PasteSucceeded);
        set => UpdateData(AdbDataFormats.PasteSucceeded, BitConverter.GetBytes((UInt32)(value ?? DragDropEffects.None)));
    }

    public DragDropEffects? PerformedDropEffect
    {
        get => GetDropEffect(AdbDataFormats.PerformedDropEffect);
        set => UpdateData(AdbDataFormats.PerformedDropEffect, BitConverter.GetBytes((UInt32)(value ?? DragDropEffects.None)));
    }

    public DragDropEffects? PreferredDropEffect
    {
        get => GetDropEffect(AdbDataFormats.PreferredDropEffect);
        set => UpdateData(AdbDataFormats.PreferredDropEffect, BitConverter.GetBytes((UInt32)(value ?? DragDropEffects.None)));
    }

    public static DragDropEffects GetPreferredDropEffect(System.Windows.IDataObject dataObject)
    {
        if (!dataObject.GetDataPresent(AdbDataFormats.PreferredDropEffect)
            || dataObject.GetData(AdbDataFormats.PreferredDropEffect) is not MemoryStream stream)
            return DragDropEffects.None;

        return (DragDropEffects)BitConverter.ToInt32(stream.ToArray());
    }

    public static void SetPreferredDropEffect(System.Windows.IDataObject dataObject, DragDropEffects dropEffects)
        => dataObject.SetData(AdbDataFormats.PreferredDropEffect, BitConverter.GetBytes((UInt32)dropEffects));

    /// <summary>
    /// Gets the DragDropEffects value (if any) previously set on the object.
    /// </summary>
    /// <param name="format">Clipboard format.</param>
    /// <returns>DragDropEffects value or null.</returns>
    private DragDropEffects? GetDropEffect(short format)
    {
        // Get the most recent setting
        DataObject? dataObject;
        lock (_dataLock)
        {
            dataObject = _dataObjects.LastOrDefault(d =>
                format == d.FORMATETC.cfFormat
                && d.FORMATETC is {
                    dwAspect: DVASPECT.DVASPECT_CONTENT,
                    tymed: TYMED.TYMED_HGLOBAL
                });
        }

        if (dataObject is not null)
        {
            // Read the value and return it
            var result = dataObject.GetData();
            if (result.Item2 == HRESULT.S_OK)
            {
                var ptr = GlobalLock(result.Item1);
                if (IntPtr.Zero != ptr)
                {
                    try
                    {
                        var length = (int)GlobalSize(ptr);
                        if (4 == length)
                        {
                            var data = new byte[length];
                            Marshal.Copy(ptr, data, 0, length);
                            return (DragDropEffects)(BitConverter.ToUInt32(data, 0));
                        }
                    }
                    finally
                    {
                        GlobalUnlock(result.Item1);
                    }
                }
            }
        }
        return null;
    }

    #region IAsyncOperation Members
    // Explicit interface implementation hides the technical details from users of VirtualFileDataObject.

    /// <summary>
    /// Called by a drop source to specify whether the data object supports asynchronous data extraction.
    /// </summary>
    /// <param name="fDoOpAsync">A Boolean value that is set to VARIANT_TRUE to indicate that an asynchronous operation is supported, or VARIANT_FALSE otherwise.</param>
    void IAsyncOperation.SetAsyncMode(int fDoOpAsync)
    {
        // Synchronous mode is no longer supported
    }

    /// <summary>
    /// Called by a drop target to determine whether the data object supports asynchronous data extraction.
    /// </summary>
    /// <param name="pfIsOpAsync">A Boolean value that is set to VARIANT_TRUE to indicate that an asynchronous operation is supported, or VARIANT_FALSE otherwise.</param>
    void IAsyncOperation.GetAsyncMode(out int pfIsOpAsync)
    {
        // Synchronous mode is no longer supported
        pfIsOpAsync = NativeMethods.VARIANT_TRUE;
    }

    /// <summary>
    /// Called by a drop target to indicate that asynchronous data extraction is starting.
    /// </summary>
    /// <param name="pbcReserved">Reserved. Set this value to NULL.</param>
    void IAsyncOperation.StartOperation(IBindCtx pbcReserved)
    {
#if !DEPLOY
        DebugLog.PrintLine("IAsyncOperation.StartOperation called");
#endif

        _inOperation = true;
    }

    /// <summary>
    /// Called by the drop source to determine whether the target is extracting data asynchronously.
    /// </summary>
    /// <param name="pfInAsyncOp">Set to VARIANT_TRUE if data extraction is being handled asynchronously, or VARIANT_FALSE otherwise.</param>
    void IAsyncOperation.InOperation(out int pfInAsyncOp)
    {
        pfInAsyncOp = _inOperation ? NativeMethods.VARIANT_TRUE : NativeMethods.VARIANT_FALSE;
    }

    /// <summary>
    /// Notifies the data object that that asynchronous data extraction has ended.
    /// </summary>
    /// <param name="hResult">An HRESULT value that indicates the outcome of the data extraction. Set to S_OK if successful, or a COM error code otherwise.</param>
    /// <param name="pbcReserved">Reserved. Set to NULL.</param>
    /// <param name="dwEffects">A DROPEFFECT value that indicates the result of an optimized move. This should be the same value that would be passed to the data object as a CFSTR_PERFORMEDDROPEFFECT format with a normal data extraction operation.</param>
    void IAsyncOperation.EndOperation(int hResult, IBindCtx pbcReserved, uint dwEffects)
    {
        var hRes = (HRESULT)hResult;
        var dwEffect = (DragDropEffects)dwEffects;

#if !DEPLOY
        DebugLog.PrintLine($"EndOperation called with hResult={hRes}, dwEffects={dwEffect}");
#endif

        _inOperation = false;

        // What the target actually did, which replaces the effect last seen in the drag (subscribers delete the source on Move)
        if (hRes == HRESULT.S_OK)
            CurrentEffect = dwEffect & ~DragDropEffects.Scroll;

        RaiseOperationCompleted(hRes);
    }

    #endregion

    /// <summary>
    /// Raised on a pool thread rather than inside the target's COM call, so subscribers can block (e.g. delete on the device).
    /// Raises run one after another, as they did inside the COM calls.
    /// </summary>
    public event EventHandler<HRESULT>? OperationCompleted;

    private readonly Lock _completionLock = new();
    private Task _completions = Task.CompletedTask;

    private void RaiseOperationCompleted(HRESULT hResult)
    {
        lock (_completionLock)
            _completions = _completions.ContinueWith(_ => InvokeOperationCompleted(hResult), TaskScheduler.Default);
    }

    internal void InvokeOperationCompleted(HRESULT hResult)
    {
        // Read when it runs, so a subscriber that unsubscribed in an earlier raise isn't called again
        if (OperationCompleted is not { } handlers)
            return;

        // Each subscriber on its own, so one that throws doesn't skip the rest (e.g. deleting the other cut files)
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<HRESULT>>())
        {
            try
            {
                handler(this, hResult);
            }
            catch (Exception e)
            {
#if !DEPLOY
                DebugLog.PrintLine($"OperationCompleted handler failed: {e.Message}");
#endif
            }
        }
    }

    /// <summary>
    /// Class representing the result of a SetData call.
    /// </summary>
    private class DataObject
    {
        /// <summary>
        /// FORMATETC structure for the data.
        /// </summary>
        public FORMATETC FORMATETC { get; init; }

        /// <summary>
        /// Func returning the data as an IntPtr and an HRESULT success code.
        /// </summary>
        public required Func<(IntPtr, HRESULT)> GetData { get; set; }
    }

    public static VirtualFileDataObject? PrepareTransfer(IEnumerable<Package> packages,
                                                        DataObjectMethod method = DataObjectMethod.DragDrop)
    {
        Data.FileActions.IsSelectionIllegalOnWindows =
        Data.FileActions.IsSelectionConflictingNames = false;

        CopyPasteService.ClearTempFolder();

        var source = Data.Active;
        var device = source.Device ?? Data.ActiveDevice;
        if (device is null)
            return null;

        VirtualFileDataObject vfdo = new(DragDropEffects.Copy, method);

        var packageList = packages.ToList();
        var files = FileHelper.GetFilesFromTree(FileHelper.GetFolderTree(packageList.Select(p => p.Path), false, Data.DeviceCts.Token, device.ID)).ToList();

        // Stamp parsed launcher icons onto the transfer files so any DragImage path prefers them
        // over the generic APK shell placeholder.
        foreach (var package in packageList)
        {
            if (package.Icon is null)
                continue;

            foreach (var file in files)
            {
                if (string.Equals(file.FullPath, package.Path, StringComparison.Ordinal)
                    || string.Equals(file.FullName, FileHelper.GetFullName(package.Path), StringComparison.Ordinal))
                {
                    file.ApplyApkIcon(package.Icon);
                }
            }

            // Single-APK packages: also stamp the sole top-level file when paths differ (apex, splits).
            if (files.Count == 1 && packageList.Count == 1)
                files[0].ApplyApkIcon(package.Icon);
        }

        vfdo.Operations = CreateShellPulls(vfdo, [.. files.Select(f => f.PrepareDescriptors(vfdo, true, device, source))], device, App.AppDispatcher);
        vfdo.SetFileDescriptors(files.SelectMany(f => f.Descriptors ?? []));
        vfdo.SetAdbDrag(files, device);

        return vfdo;
    }

    public static VirtualFileDataObject? PrepareTransfer(IEnumerable<FileClass> files,
                                                        DragDropEffects preferredEffect = DragDropEffects.Copy,
                                                        DataObjectMethod method = DataObjectMethod.DragDrop)
    {
        CopyPasteService.ClearTempFolder();

        var source = Data.Active;
        var device = source.Device ?? Data.ActiveDevice;
        if (device is null)
            return null;

        var actions = source.Actions;
        var selectedFiles = source.SelectedFiles;
        // With names substituted, these only rename the copies, and the content is included
        var illegalOnWindows = !FileHelper.FileNameLegal(selectedFiles, RenameTarget.Windows);
        var illegalNaming = !actions.IsRecycleBin
            && !actions.IsAppDrive
            && !FileHelper.FileNameLegal(selectedFiles, RenameTarget.RestrictedNaming);
        FileActionLogic.SetSelectionNaming(actions, selectedFiles, illegalOnWindows, illegalNaming);
        actions.IsSelectionConflictingNames = selectedFiles.Select(f => f.FullName)
            .Distinct(StringComparer.InvariantCultureIgnoreCase)
            .Count() != selectedFiles.Count();

        VirtualFileDataObject vfdo = new(preferredEffect, method);

        var fileList = files.ToList();
        Data.SearchTransferParent = actions.IsSearchMode
            ? FileHelper.GetSearchTransferParent(fileList)
            : null;

        var includeContent =
            preferredEffect is not DragDropEffects.Link
            && !actions.IsSelectionIllegalOnWindows
            && !actions.IsSelectionIllegalNaming
            && !actions.IsSelectionConflictingNames
            && !actions.IsRecycleBin;

        if (includeContent)
        {
            Data.RuntimeSettings.MainCursor = Cursors.AppStarting;
            var fileSnapshot = fileList;
            Task.Run(() =>
            {
                // Prepare file ops recursively for folders
                return CreateShellPulls(vfdo, [.. fileSnapshot.Select(f => f.PrepareDescriptors(vfdo, true, device, source))], device, App.AppDispatcher);
            }).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
#if !DEPLOY
                    DebugLog.PrintLine($"PrepareDescriptors failed: {t.Exception?.GetBaseException().Message}");
#endif
                    App.SafeInvoke(() => Data.RuntimeSettings.MainCursor = Cursors.Arrow);
                    return;
                }

                App.SafeInvoke(() =>
                {
                    var descriptors = fileSnapshot
                        .Where(f => f.Descriptors is not null)
                        .SelectMany(f => f.Descriptors!)
                        .ToList();

                    vfdo.SetFileDescriptors(descriptors);
                    // Refresh self clipboard/drag UI now that real descriptors exist.
                    if (Data.CopyPaste.IsAndroid)
                        Data.CopyPaste.UpdateSelfVFDO(Data.CopyPaste.IsDrag);

                    Data.RuntimeSettings.MainCursor = Cursors.Arrow;
                });

                vfdo.Operations = t.Result;
            });

            // We add these empty formats as placeholders, the data will be replaced once it is ready.
            // This is done even when no folders are selected and we have all files beforehand.
            // When sending data to the clipboard, if all data is available immediately,
            // File Explorer will read the file contents to memory as soon as they appear in the clipboard.
            vfdo.SetData(AdbDataFormats.FileDescriptor, []);
            vfdo.SetData(AdbDataFormats.FileContents, []);
            SelfFileGroup = new([]);
        }
        else // When the selection is illegal for Windows
        {
            // Next we provide the real file descriptors and file contents.
            // File Explorer isn't supposed to use them, but since it's already implemented,
            // might as well leave it for any other app to use.
            fileList.ForEach(f => f.PrepareDescriptors(vfdo, false, device, source));
            vfdo.SetFileDescriptors(fileList.SelectMany(f => f.Descriptors ?? []), false);
        }

        // Finally we provide the ADB drag data, which only we recongize
        vfdo.SetAdbDrag(fileList, device);

        return vfdo;
    }

    /// <summary>
    /// The ops the shell's streams are pulled through: one per group of items sharing a parent, as with a regular pull.
    /// An item staged out of an archive has a staging of its own to clean up, so an op of its own.
    /// </summary>
    internal static List<FileSyncOperation> CreateShellPulls(VirtualFileDataObject vfdo, IReadOnlyList<FileClass.ShellPullItem> items, LogicalDeviceViewModel device, Dispatcher dispatcher)
    {
        // Unused, as the files go to the shell; the op shows its destination as Windows
        SyncFile target = new(Data.RuntimeSettings.TempDragPath, AbstractFile.FileType.Folder) { PathType = AbstractFile.FilePathType.Windows };
        List<(FileSyncOperation Op, List<FileClass.ShellPullItem> Items)> groups = [];

        foreach (var item in items.Where(i => i.StagingRoot is not null))
        {
            var op = FileSyncOperation.PullFile(item.Source, target, device, dispatcher);
            op.SetArchivePullSource(item.ArchivePath!, item.InternalPath!, item.StagingRoot!, item.File.FullPath);
            groups.Add((op, [item]));
        }

        foreach (var group in items.Where(i => i.StagingRoot is null).GroupBy(i => i.Source.ParentPath))
        {
            List<FileClass.ShellPullItem> members = [.. group];

            FileSyncOperation op;
            if (members.Count == 1)
                op = FileSyncOperation.PullFile(members[0].Source, target, device, dispatcher);
            else
                op = FileSyncOperation.SyncBatch(FileOperation.OperationType.Pull, [.. members.Select(m => m.Source)], target, device, dispatcher);

            groups.Add((op, members));
        }

        foreach (var (op, members) in groups)
        {
            op.StreamToShell(members.SelectMany(m => m.StreamOrder));
            vfdo.OperationCompleted += (_, hResult) => op.EndShellStream(hResult == HRESULT.S_OK);

            foreach (var member in members)
                member.File.AttachShellPull(op);
        }

        return [.. groups.Select(g => g.Op)];
    }

    public enum DataObjectMethod
    {
        DragDrop,
        Clipboard,
    }

    public void SendObjectToShell(DataObjectMethod method, DependencyObject? dragSource = null, DragDropEffects allowedEffects = DragDropEffects.None)
    {
        Method = method;

        try
        {
            if (method is DataObjectMethod.DragDrop)
            {
                DoDragDrop(dragSource, allowedEffects);
            }
            else if (method is DataObjectMethod.Clipboard)
            {
                CurrentEffect = allowedEffects;
                PerformedDropEffect = allowedEffects;

                // Files streamed live from a device don't belong in clipboard history or on the user's other devices
                UpdateData(AdbDataFormats.CanIncludeInClipboardHistory, BitConverter.GetBytes(0));
                UpdateData(AdbDataFormats.CanUploadToCloudClipboard, BitConverter.GetBytes(0));

                Clipboard.SetDataObject(this);
            }
            else
                throw new NotSupportedException();
        }
        catch (COMException)
        {
            // Failure; no way to recover
        }
    }

    /// <summary>
    /// Initiates a drag-and-drop operation.
    /// </summary>
    /// <param name="dragSource">A reference to the dependency object that is the source of the data being dragged.</param>
    /// <param name="allowedEffects">One of the DragDropEffects values that specifies permitted effects of the drag-and-drop operation.</param>
    /// <returns>One of the DragDropEffects values that specifies the final effect that was performed during the drag-and-drop operation.</returns>
    /// <remarks>
    /// Call this method instead of System.Windows.DragDrop.DoDragDrop because this method handles IDataObject better.
    /// </remarks>
    public void DoDragDrop(DependencyObject? dragSource, DragDropEffects allowedEffects)
    {
        // Tells targets the drag is still on, so they hold off on the file contents until the drop
        var contentIncluded = IsContentIncluded;
        if (contentIncluded)
            UpdateData(AdbDataFormats.DragLoop, BitConverter.GetBytes(1));

        try
        {
            NativeMethods.MDoDragDrop(this, new DropSource(this), allowedEffects);
        }
        catch (Exception e)
        {
#if !DEPLOY
            DebugLog.PrintLine($"Exception in DoDragDrop: {e.Message}");
#endif
        }
        finally
        {
            if (contentIncluded)
                UpdateData(AdbDataFormats.DragLoop, BitConverter.GetBytes(0));
        }
    }

    /// <summary>
    /// Contains the methods for generating visual feedback to the end user and for cancelling or completing the drag-and-drop operation.
    /// </summary>
    private class DropSource(VirtualFileDataObject vfdo) : NativeMethods.IDropSource
    {
        /// <summary>
        /// Determines whether a drag-and-drop operation should continue.
        /// </summary>
        /// <param name="fEscapePressed">Indicates whether the Esc key has been pressed since the previous call to QueryContinueDrag or to DoDragDrop if this is the first call to QueryContinueDrag. A TRUE value indicates the end user has pressed the escape key; a FALSE value indicates it has not been pressed.</param>
        /// <param name="grfKeyState">The current state of the keyboard modifier keys on the keyboard. Possible values can be a combination of any of the flags MK_CONTROL, MK_SHIFT, MK_ALT, MK_BUTTON, MK_LBUTTON, MK_MBUTTON, and MK_RBUTTON.</param>
        /// <returns>This method returns S_OK/DRAGDROP_S_DROP/DRAGDROP_S_CANCEL on success.</returns>
        public int QueryContinueDrag(int fEscapePressed, uint grfKeyState)
        {
            var escapePressed = (0 != fEscapePressed);
            vfdo.DragModifiers = (DragDropKeyStates)grfKeyState;

            HRESULT res = HRESULT.S_OK;

            if (escapePressed)
            {
                res = HRESULT.DRAGDROP_S_CANCEL;
            }
            else
            {
                if (vfdo.DragModifiers.HasFlag(DragDropKeyStates.RightMouseButton))
                    res = HRESULT.DRAGDROP_S_CANCEL;
                else if (!vfdo.DragModifiers.HasFlag(DragDropKeyStates.LeftMouseButton))
                {
                    res = vfdo.CurrentEffect is DragDropEffects.None
                        ? HRESULT.DRAGDROP_S_CANCEL
                        : HRESULT.DRAGDROP_S_DROP;
                }
            }

            if (res != HRESULT.S_OK)
            {
                Data.CopyPaste.DragBitmap = null;
                Data.CopyPaste.DragStatus = CopyPasteService.DragState.None;
            }
            Data.CopyPaste.DragResult = res;

#if !DEPLOY
            DebugLog.PrintLine($"QueryContinueDrag result: {res}");
#endif

            return (int)res;
        }

        /// <summary>
        /// Gives visual feedback to an end user during a drag-and-drop operation.
        /// </summary>
        /// <param name="dwEffect">The DROPEFFECT value returned by the most recent call to IDropTarget::DragEnter, IDropTarget::DragOver, or IDropTarget::DragLeave. </param>
        public int GiveFeedback(uint dwEffect)
        {
            var dragDropEffects = (DragDropEffects)dwEffect & ~DragDropEffects.Scroll;

            // A shell target's DragEnter reports every effect it allows; keep one, preferring Copy, as Move deletes the source
            if (dragDropEffects.HasFlag(DragDropEffects.Copy))
                dragDropEffects = DragDropEffects.Copy;
            else if (dragDropEffects.HasFlag(DragDropEffects.Move))
                dragDropEffects = DragDropEffects.Move;

            if (!Data.CopyPaste.MouseWithinApp)
            {
                // When content is illegal for Windows, or user attempts to create a link - display 🚫
                if (vfdo.DragModifiers.HasFlag(DragDropKeyStates.AltKey) || !vfdo.IsContentIncluded)
                    dragDropEffects = DragDropEffects.None;
            }

            vfdo.CurrentEffect = dragDropEffects;

#if !DEPLOY
            DebugLog.PrintLine($"GiveFeedback dwEffect: {dragDropEffects}");
#endif

            // Set default cursor when cursor control is manual
            if (dragDropEffects is DragDropEffects.None)
                Mouse.SetCursor(Cursors.No);
            else
                Mouse.SetCursor(Cursors.Arrow);

            return (int)HRESULT.S_OK;
        }
    }

    public static IStream GetFileContents(System.Windows.IDataObject dataObject, int index)
        => GetFileContents((System.Runtime.InteropServices.ComTypes.IDataObject)dataObject, index);

    public static IStream GetFileContents(System.Runtime.InteropServices.ComTypes.IDataObject dataObject, int index)
        => (IStream)GetFileContentsObject(dataObject, index);

    /// <summary>The FileContents stream: a COM proxy, or the managed stream itself when served in this process.</summary>
    public static object GetFileContentsObject(System.Runtime.InteropServices.ComTypes.IDataObject dataObject, int index)
    {
        var fmtEtc = CreateFormat(AdbDataFormats.FileContents, index);

        // A source that registers its contents as memory refuses a request for a stream alone (Firefox's link shortcuts)
        fmtEtc.tymed |= TYMED.TYMED_HGLOBAL;

        dataObject.GetData(ref fmtEtc, out STGMEDIUM medium);

        if (medium.tymed is TYMED.TYMED_HGLOBAL)
            return NativeMethods.TakeHGlobalAsStream(ref medium);

        // The wrapper holds its own reference, so the one the medium handed over is released
        var stream = Marshal.GetObjectForIUnknown(medium.unionmember);
        Marshal.Release(medium.unionmember);

        return stream;
    }
}
