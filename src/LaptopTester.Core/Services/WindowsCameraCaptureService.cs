using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LaptopTester.Core.Services;

public sealed record CameraDeviceInfo(int Index, string Name, string SymbolicLink);

public sealed record CameraFrameData(byte[] Bgr32Pixels, int Width, int Height, int Stride);

public enum CameraPrivacyStatus
{
    Allowed,
    DeniedByWindowsPolicy,
    Unknown
}

public sealed record CameraStartResult(
    bool Started,
    string? DeviceName,
    int Width,
    int Height,
    bool AccessDenied,
    string? ErrorDetail);

/// <summary>
/// Native Windows Media Foundation (mfplat/mf/mfreadwrite) webcam enumeration, Windows privacy check,
/// and live BGR32 frame capture service. Runs capture on a dedicated MTA thread with deterministic COM cleanup.
/// </summary>
public sealed class WindowsCameraCaptureService : IDisposable
{
    private const uint MF_VERSION = 0x00020070;
    private const uint MFSTARTUP_LITE = 0x00000001;
    private const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC;
    private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
    private const uint MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED = 0x00000020;
    private const int E_ACCESSDENIED = unchecked((int)0x80070005);

    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME = new("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK = new("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f");
    private static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_YUY2 = new("32595559-0000-0010-8000-00aa00389b71");
    private static readonly Guid IID_IMFMediaSource = new("279a808d-aec7-40c8-9c6b-a6b492c78a66");

    private readonly object _lifecycleLock = new();
    private CancellationTokenSource? _captureCts;
    private Thread? _captureThread;
    private volatile bool _isCapturing;

    public bool IsCapturing => _isCapturing;

    public event EventHandler<CameraFrameData>? FrameCaptured;
    public event EventHandler<string>? CaptureError;

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mf.dll", ExactSpelling = true)]
    private static extern int MFEnumDeviceSources(IMFAttributes pAttributes, out IntPtr pppSourceActivate, out uint pcSourceActivate);

    [DllImport("mfreadwrite.dll", ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromMediaSource(
        IMFMediaSource pMediaSource,
        IMFAttributes? pAttributes,
        out IMFSourceReader ppSourceReader);

    /// <summary>Checks Windows Camera Privacy ConsentStore registry settings for desktop applications.</summary>
    public CameraPrivacyStatus CheckWindowsPrivacyPolicy()
    {
        try
        {
            string?[] values =
            [
                ReadConsentValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam"),
                ReadConsentValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam"),
                ReadConsentValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam\NonPackaged")
            ];

            if (values.Any(v => string.Equals(v, "Deny", StringComparison.OrdinalIgnoreCase)))
                return CameraPrivacyStatus.DeniedByWindowsPolicy;
            if (values.Any(v => string.Equals(v, "Allow", StringComparison.OrdinalIgnoreCase)))
                return CameraPrivacyStatus.Allowed;
        }
        catch
        {
        }

        return CameraPrivacyStatus.Unknown;
    }

    private static string? ReadConsentValue(RegistryKey hive, string subKeyPath)
    {
        using var key = hive.OpenSubKey(subKeyPath, writable: false);
        return key?.GetValue("Value") as string;
    }

    /// <summary>Enumerates active video capture cameras directly from the Windows Media Foundation subsystem.</summary>
    public IReadOnlyList<CameraDeviceInfo> EnumerateVideoDevices()
    {
        var result = new List<CameraDeviceInfo>();
        int startHr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
        if (startHr < 0)
            return result;

        IMFAttributes? attrs = null;
        IntPtr devicesPtr = IntPtr.Zero;
        uint count = 0;
        var activates = new List<IMFActivate>();

        try
        {
            if (MFCreateAttributes(out attrs, 1) < 0 || attrs is null)
                return result;

            Guid keyType = MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
            Guid valVidCap = MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
            if (attrs.SetGUID(ref keyType, ref valVidCap) < 0)
                return result;

            if (MFEnumDeviceSources(attrs, out devicesPtr, out count) < 0 || devicesPtr == IntPtr.Zero || count == 0)
                return result;

            for (int i = 0; i < count; i++)
            {
                IntPtr rawPtr = Marshal.ReadIntPtr(devicesPtr, i * IntPtr.Size);
                if (rawPtr == IntPtr.Zero) continue;
                var activate = (IMFActivate)Marshal.GetObjectForIUnknown(rawPtr);
                Marshal.Release(rawPtr);
                activates.Add(activate);

                string name = GetAttributeString(activate, MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME) ?? $"Camera {i + 1}";
                string link = GetAttributeString(activate, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK) ?? "";
                result.Add(new CameraDeviceInfo(i, name, link));
            }
        }
        catch
        {
        }
        finally
        {
            foreach (var act in activates)
                ReleaseComQuietly(act);
            if (devicesPtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(devicesPtr);
            ReleaseComQuietly(attrs);
            try { MFShutdown(); } catch { }
        }

        return result;
    }

    /// <summary>Starts streaming live BGR32 video frames from the selected Windows camera device.</summary>
    public Task<CameraStartResult> StartCaptureAsync(int deviceIndex = 0)
    {
        lock (_lifecycleLock)
        {
            StopCaptureCore();

            var cts = new CancellationTokenSource();
            var startTcs = new TaskCompletionSource<CameraStartResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            var thread = new Thread(() => CaptureThreadMain(deviceIndex, cts.Token, startTcs))
            {
                IsBackground = true,
                Name = "LaptopTester-CameraCapture"
            };
            thread.SetApartmentState(ApartmentState.MTA);

            _captureCts = cts;
            _captureThread = thread;
            thread.Start();

            return startTcs.Task;
        }
    }

    /// <summary>Stops live camera streaming and immediately releases the webcam hardware.</summary>
    public void StopCapture()
    {
        lock (_lifecycleLock)
        {
            StopCaptureCore();
        }
    }

    private void StopCaptureCore()
    {
        var cts = _captureCts;
        var thread = _captureThread;
        _captureCts = null;
        _captureThread = null;
        _isCapturing = false;

        try { cts?.Cancel(); } catch { }

        if (thread is { IsAlive: true } && thread != Thread.CurrentThread)
            thread.Join(2500);

        try { cts?.Dispose(); } catch { }
    }

    private void CaptureThreadMain(int requestedIndex, CancellationToken ct, TaskCompletionSource<CameraStartResult> startTcs)
    {
        bool mfStarted = false;
        IMFAttributes? enumAttrs = null;
        IMFAttributes? readerAttrs = null;
        IntPtr devicesPtr = IntPtr.Zero;
        var activates = new List<IMFActivate>();
        IMFMediaSource? mediaSource = null;
        IMFSourceReader? reader = null;
        IMFMediaType? reqType = null;
        IMFMediaType? curType = null;

        try
        {
            int hr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
            if (hr < 0)
            {
                startTcs.TrySetResult(new CameraStartResult(false, null, 0, 0, false, $"MFStartup failed (0x{hr:X8})"));
                return;
            }
            mfStarted = true;

            hr = MFCreateAttributes(out enumAttrs, 1);
            if (hr < 0 || enumAttrs is null)
            {
                startTcs.TrySetResult(new CameraStartResult(false, null, 0, 0, false, $"MFCreateAttributes failed (0x{hr:X8})"));
                return;
            }

            Guid srcTypeKey = MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
            Guid vidCapGuid = MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
            enumAttrs.SetGUID(ref srcTypeKey, ref vidCapGuid);

            hr = MFEnumDeviceSources(enumAttrs, out devicesPtr, out uint count);
            if (hr < 0 || devicesPtr == IntPtr.Zero || count == 0)
            {
                startTcs.TrySetResult(new CameraStartResult(false, null, 0, 0, hr == E_ACCESSDENIED,
                    count == 0 ? "No active webcam detected by Windows Media Foundation" : $"MFEnumDeviceSources failed (0x{hr:X8})"));
                return;
            }

            for (int i = 0; i < count; i++)
            {
                IntPtr rawPtr = Marshal.ReadIntPtr(devicesPtr, i * IntPtr.Size);
                if (rawPtr == IntPtr.Zero) continue;
                var act = (IMFActivate)Marshal.GetObjectForIUnknown(rawPtr);
                Marshal.Release(rawPtr);
                activates.Add(act);
            }

            if (activates.Count == 0)
            {
                startTcs.TrySetResult(new CameraStartResult(false, null, 0, 0, false, "No camera activation endpoint available"));
                return;
            }

            int idx = Math.Clamp(requestedIndex, 0, activates.Count - 1);
            var selectedActivate = activates[idx];
            string deviceName = GetAttributeString(selectedActivate, MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME) ?? $"Camera {idx + 1}";

            Guid iidSource = IID_IMFMediaSource;
            hr = selectedActivate.ActivateObject(ref iidSource, out IntPtr sourcePtr);
            if (hr < 0 || sourcePtr == IntPtr.Zero)
            {
                startTcs.TrySetResult(new CameraStartResult(false, deviceName, 0, 0, hr == E_ACCESSDENIED,
                    $"Could not open camera '{deviceName}' (0x{hr:X8})"));
                return;
            }
            mediaSource = (IMFMediaSource)Marshal.GetObjectForIUnknown(sourcePtr);
            Marshal.Release(sourcePtr);

            hr = MFCreateAttributes(out readerAttrs, 1);
            if (hr >= 0 && readerAttrs is not null)
            {
                Guid vpKey = MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING;
                readerAttrs.SetUINT32(ref vpKey, 1);
            }

            hr = MFCreateSourceReaderFromMediaSource(mediaSource, readerAttrs, out reader);
            if (hr < 0 || reader is null)
            {
                startTcs.TrySetResult(new CameraStartResult(false, deviceName, 0, 0, hr == E_ACCESSDENIED,
                    $"Could not create camera stream reader (0x{hr:X8})"));
                return;
            }

            // Prefer RGB32 (handled automatically by Windows MF Video Processing), with YUY2 fallback
            bool isYuy2 = false;
            hr = ConfigureOutputFormat(reader, MFVideoFormat_RGB32, out reqType);
            if (hr < 0)
            {
                ReleaseComQuietly(reqType);
                reqType = null;
                hr = ConfigureOutputFormat(reader, MFVideoFormat_YUY2, out reqType);
                if (hr < 0)
                {
                    startTcs.TrySetResult(new CameraStartResult(false, deviceName, 0, 0, hr == E_ACCESSDENIED,
                        $"Camera format negotiation failed (0x{hr:X8})"));
                    return;
                }
                isYuy2 = true;
            }

            int width = 640;
            int height = 480;
            int defaultStride = isYuy2 ? width * 2 : width * 4;
            if (reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, out curType) >= 0 && curType is not null)
            {
                ReadVideoDimensions(curType, isYuy2, ref width, ref height, ref defaultStride);
                ReleaseComQuietly(curType);
                curType = null;
            }

            _isCapturing = true;
            startTcs.TrySetResult(new CameraStartResult(true, deviceName, width, height, false, null));

            int consecutiveErrors = 0;
            while (!ct.IsCancellationRequested && _isCapturing)
            {
                hr = reader.ReadSample(
                    MF_SOURCE_READER_FIRST_VIDEO_STREAM,
                    0,
                    out _,
                    out uint streamFlags,
                    out _,
                    out IMFSample? sample);

                if (ct.IsCancellationRequested || !_isCapturing)
                {
                    ReleaseComQuietly(sample);
                    break;
                }

                if (hr < 0)
                {
                    ReleaseComQuietly(sample);
                    consecutiveErrors++;
                    if (hr == E_ACCESSDENIED || consecutiveErrors >= 15)
                    {
                        CaptureError?.Invoke(this, $"Camera stream interrupted (0x{hr:X8})");
                        break;
                    }
                    Thread.Sleep(40);
                    continue;
                }

                consecutiveErrors = 0;

                if ((streamFlags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0)
                {
                    if (reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, out var updatedMt) >= 0 && updatedMt is not null)
                    {
                        ReadVideoDimensions(updatedMt, isYuy2, ref width, ref height, ref defaultStride);
                        ReleaseComQuietly(updatedMt);
                    }
                }

                if ((streamFlags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                {
                    ReleaseComQuietly(sample);
                    break;
                }

                if (sample is null)
                {
                    Thread.Sleep(15);
                    continue;
                }

                IMFMediaBuffer? buffer = null;
                try
                {
                    if (sample.ConvertToContiguousBuffer(out buffer) >= 0 && buffer is not null)
                    {
                        if (buffer.Lock(out IntPtr dataPtr, out _, out uint currentLen) >= 0 && dataPtr != IntPtr.Zero && currentLen > 0)
                        {
                            try
                            {
                                byte[]? pixels = isYuy2
                                    ? ConvertYuy2ToBgr32(dataPtr, (int)currentLen, width, height, defaultStride)
                                    : CopyRgb32ToTopDownBgr32(dataPtr, (int)currentLen, width, height, defaultStride);

                                if (pixels is not null)
                                {
                                    FrameCaptured?.Invoke(this, new CameraFrameData(pixels, width, height, width * 4));
                                }
                            }
                            finally
                            {
                                try { buffer.Unlock(); } catch { }
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    ReleaseComQuietly(buffer);
                    ReleaseComQuietly(sample);
                }
            }
        }
        catch (Exception ex)
        {
            startTcs.TrySetResult(new CameraStartResult(false, null, 0, 0, false, ex.Message));
        }
        finally
        {
            _isCapturing = false;
            ReleaseComQuietly(curType);
            ReleaseComQuietly(reqType);
            ReleaseComQuietly(reader);
            if (mediaSource is not null)
            {
                try { mediaSource.Shutdown(); } catch { }
                ReleaseComQuietly(mediaSource);
            }
            foreach (var act in activates)
                ReleaseComQuietly(act);
            if (devicesPtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(devicesPtr);
            ReleaseComQuietly(readerAttrs);
            ReleaseComQuietly(enumAttrs);
            if (mfStarted)
            {
                try { MFShutdown(); } catch { }
            }
        }
    }

    private static int ConfigureOutputFormat(IMFSourceReader reader, Guid subtype, out IMFMediaType? mediaType)
    {
        mediaType = null;
        int hr = MFCreateMediaType(out var mt);
        if (hr < 0 || mt is null) return hr;

        Guid majorKey = MF_MT_MAJOR_TYPE;
        Guid videoGuid = MFMediaType_Video;
        mt.SetGUID(ref majorKey, ref videoGuid);

        Guid subKey = MF_MT_SUBTYPE;
        Guid subVal = subtype;
        mt.SetGUID(ref subKey, ref subVal);

        mediaType = mt;
        return reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, mt);
    }

    private static void ReadVideoDimensions(IMFMediaType mt, bool isYuy2, ref int width, ref int height, ref int stride)
    {
        Guid frameSizeKey = MF_MT_FRAME_SIZE;
        if (mt.GetUINT64(ref frameSizeKey, out ulong packed) >= 0)
        {
            int w = (int)(packed >> 32);
            int h = (int)(packed & 0xFFFFFFFF);
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
            }
        }

        Guid strideKey = MF_MT_DEFAULT_STRIDE;
        if (mt.GetUINT32(ref strideKey, out uint rawStride) >= 0 && rawStride != 0)
            stride = unchecked((int)rawStride);
        else
            stride = isYuy2 ? width * 2 : width * 4;
    }

    internal static byte[]? CopyRgb32ToTopDownBgr32(IntPtr srcPtr, int srcLength, int width, int height, int defaultStride)
    {
        if (width <= 0 || height <= 0) return null;
        int dstStride = width * 4;
        int absSrcStride = Math.Abs(defaultStride);
        if (absSrcStride < dstStride) absSrcStride = dstStride;
        if (srcLength < absSrcStride * height) return null;

        byte[] dst = new byte[dstStride * height];
        bool bottomUp = defaultStride < 0;

        if (!bottomUp && absSrcStride == dstStride)
        {
            Marshal.Copy(srcPtr, dst, 0, dst.Length);
            return dst;
        }

        for (int y = 0; y < height; y++)
        {
            int srcRow = bottomUp ? (height - 1 - y) : y;
            IntPtr rowPtr = IntPtr.Add(srcPtr, srcRow * absSrcStride);
            Marshal.Copy(rowPtr, dst, y * dstStride, dstStride);
        }
        return dst;
    }

    internal static byte[]? ConvertYuy2ToBgr32(IntPtr srcPtr, int srcLength, int width, int height, int defaultStride)
    {
        if (width <= 0 || height <= 0) return null;
        int srcStride = Math.Abs(defaultStride);
        if (srcStride < width * 2) srcStride = width * 2;
        if (srcLength < srcStride * height) return null;

        byte[] raw = new byte[srcStride * height];
        Marshal.Copy(srcPtr, raw, 0, raw.Length);
        return ConvertYuy2BytesToBgr32(raw, width, height, srcStride);
    }

    internal static byte[] ConvertYuy2BytesToBgr32(byte[] raw, int width, int height, int srcStride)
    {
        int dstStride = width * 4;
        byte[] dst = new byte[dstStride * height];

        for (int y = 0; y < height; y++)
        {
            int sOff = y * srcStride;
            int dOff = y * dstStride;
            for (int x = 0; x + 1 < width; x += 2)
            {
                int y0 = raw[sOff] - 16;
                int u = raw[sOff + 1] - 128;
                int y1 = raw[sOff + 2] - 16;
                int v = raw[sOff + 3] - 128;
                sOff += 4;

                WriteBgrPixel(dst, dOff, y0, u, v);
                WriteBgrPixel(dst, dOff + 4, y1, u, v);
                dOff += 8;
            }
        }
        return dst;
    }

    private static void WriteBgrPixel(byte[] dst, int offset, int c, int d, int e)
    {
        int r = (298 * c + 409 * e + 128) >> 8;
        int g = (298 * c - 100 * d - 208 * e + 128) >> 8;
        int b = (298 * c + 516 * d + 128) >> 8;
        dst[offset] = (byte)Math.Clamp(b, 0, 255);
        dst[offset + 1] = (byte)Math.Clamp(g, 0, 255);
        dst[offset + 2] = (byte)Math.Clamp(r, 0, 255);
        dst[offset + 3] = 255;
    }

    private static string? GetAttributeString(IMFAttributes attrs, Guid key)
    {
        Guid k = key;
        if (attrs.GetAllocatedString(ref k, out IntPtr strPtr, out _) < 0 || strPtr == IntPtr.Zero)
            return null;
        try
        {
            return Marshal.PtrToStringUni(strPtr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(strPtr);
        }
    }

    private static void ReleaseComQuietly(object? comObj)
    {
        if (comObj is not null && Marshal.IsComObject(comObj))
        {
            try { Marshal.ReleaseComObject(comObj); } catch { }
        }
    }

    public void Dispose() => StopCapture();

    #region Media Foundation COM Interfaces (Exact Windows SDK Vtable Layout)

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        [PreserveSig] int GetItem([In] ref Guid guidKey, IntPtr pValue);
        [PreserveSig] int GetItemType([In] ref Guid guidKey, out uint pType);
        [PreserveSig] int CompareItem([In] ref Guid guidKey, IntPtr value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
        [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
        [PreserveSig] int GetDouble([In] ref Guid guidKey, out double pfValue);
        [PreserveSig] int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
        [PreserveSig] int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] int GetBlob([In] ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] int SetItem([In] ref Guid guidKey, IntPtr value);
        [PreserveSig] int DeleteItem([In] ref Guid guidKey);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
        [PreserveSig] int SetDouble([In] ref Guid guidKey, double fValue);
        [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        [PreserveSig] int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] int SetBlob([In] ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint pcItems);
        [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] int CopyAllItems(IMFAttributes pDest);
    }

    [ComImport, Guid("7fee9e9a-4a89-47a6-899c-b6a53a70fb67"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFActivate : IMFAttributes
    {
        [PreserveSig] new int GetItem([In] ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType([In] ref Guid guidKey, out uint pType);
        [PreserveSig] new int CompareItem([In] ref Guid guidKey, IntPtr value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] new int GetUINT32([In] ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64([In] ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble([In] ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob([In] ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem([In] ref Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem([In] ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In] ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble([In] ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        [PreserveSig] new int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob([In] ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
        [PreserveSig] int ActivateObject([In] ref Guid riid, out IntPtr ppv);
        [PreserveSig] int ShutdownObject();
        [PreserveSig] int DetachObject();
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType : IMFAttributes
    {
        [PreserveSig] new int GetItem([In] ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType([In] ref Guid guidKey, out uint pType);
        [PreserveSig] new int CompareItem([In] ref Guid guidKey, IntPtr value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] new int GetUINT32([In] ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64([In] ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble([In] ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob([In] ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem([In] ref Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem([In] ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In] ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble([In] ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        [PreserveSig] new int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob([In] ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
        [PreserveSig] int GetMajorType(out Guid pguidMajorType);
        [PreserveSig] int IsCompressedFormat([MarshalAs(UnmanagedType.Bool)] out bool pfCompressed);
        [PreserveSig] int IsEqual(IMFMediaType pIMediaType, out uint pdwFlags);
        [PreserveSig] int GetRepresentation(Guid guidRepresentation, out IntPtr ppvRepresentation);
        [PreserveSig] int FreeRepresentation(Guid guidRepresentation, IntPtr pvRepresentation);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample : IMFAttributes
    {
        [PreserveSig] new int GetItem([In] ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType([In] ref Guid guidKey, out uint pType);
        [PreserveSig] new int CompareItem([In] ref Guid guidKey, IntPtr value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
        [PreserveSig] new int GetUINT32([In] ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64([In] ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble([In] ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob([In] ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem([In] ref Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem([In] ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In] ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble([In] ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        [PreserveSig] new int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob([In] ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
        [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
        [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
        [PreserveSig] int GetSampleTime(out long phnsSampleTime);
        [PreserveSig] int SetSampleTime(long hnsSampleTime);
        [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
        [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
        [PreserveSig] int GetBufferCount(out uint pcBuffers);
        [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
        [PreserveSig] int AddBuffer(IMFMediaBuffer pBuffer);
        [PreserveSig] int RemoveBufferByIndex(uint dwIndex);
        [PreserveSig] int RemoveAllBuffers();
        [PreserveSig] int GetTotalLength(out uint pcbTotalLength);
        [PreserveSig] int CopyToBuffer(IMFMediaBuffer pBuffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
        [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
        [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
    }

    [ComImport, Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaSource
    {
        // IMFMediaEventGenerator vtable slots
        [PreserveSig] int GetEvent(uint dwFlags, out IntPtr ppEvent);
        [PreserveSig] int BeginGetEvent(IntPtr pCallback, IntPtr punkState);
        [PreserveSig] int EndGetEvent(IntPtr pResult, out IntPtr ppEvent);
        [PreserveSig] int QueueEvent(uint met, [In] ref Guid guidExtendedType, int hrStatus, IntPtr pvValue);
        // IMFMediaSource vtable slots
        [PreserveSig] int GetCharacteristics(out uint pdwCharacteristics);
        [PreserveSig] int CreatePresentationDescriptor(out IntPtr ppPresentationDescriptor);
        [PreserveSig] int Start(IntPtr pPresentationDescriptor, [In] ref Guid pguidTimeFormat, IntPtr pvarStartPosition);
        [PreserveSig] int Stop();
        [PreserveSig] int Pause();
        [PreserveSig] int Shutdown();
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] out bool pfSelected);
        [PreserveSig] int SetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] bool fSelected);
        [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
        [PreserveSig] int SetCurrentPosition([In] ref Guid guidTimeFormat, IntPtr varPosition);
        [PreserveSig] int ReadSample(uint dwStreamIndex, uint dwControlFlags, out uint pdwActualStreamIndex, out uint pdwStreamFlags, out long pllTimestamp, out IMFSample? ppSample);
        [PreserveSig] int Flush(uint dwStreamIndex);
        [PreserveSig] int GetServiceForStream(uint dwStreamIndex, [In] ref Guid guidService, [In] ref Guid riid, out IntPtr ppvObject);
        [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, [In] ref Guid guidAttribute, IntPtr pvarAttribute);
    }

    #endregion
}
