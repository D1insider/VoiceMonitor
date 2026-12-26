using System.Runtime.InteropServices;
using static VoiceMonitor.TranslateExtension;

namespace VoiceMonitor;

internal sealed record AudioDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

internal enum AudioFlow { Render, Capture }

internal static class CoreAudio
{
    private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly PropertyKey FriendlyName = new()
    {
        Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        Id = 14
    };

    public static IDeviceEnumerator CreateEnumerator() =>
        (IDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass, true)!)!;

    public static IReadOnlyList<AudioDevice> ListDevices(IDeviceEnumerator enumerator, AudioFlow flow)
    {
        enumerator.EnumAudioEndpoints(flow, 1, out var collection);
        try
        {
            collection.GetCount(out uint count);
            List<AudioDevice> devices = [];
            for (uint index = 0; index < count; index++)
            {
                collection.Item(index, out var device);
                try
                {
                    device.GetId(out string id);
                    devices.Add(new AudioDevice(id, ReadName(device)));
                }
                catch (COMException)
                {
                    // The endpoint may have disappeared while refreshing.
                }
                finally
                {
                    Release(device);
                }
            }

            var duplicateNames = devices.GroupBy(device => device.Name)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet();
            Dictionary<string, int> nameCounts = [];
            return devices.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(device => device.Id, StringComparer.Ordinal).Select(device =>
                {
                    if (!duplicateNames.Contains(device.Name))
                        return device;

                    int number = nameCounts.GetValueOrDefault(device.Name) + 1;
                    nameCounts[device.Name] = number;
                    return device with { Name = $"{device.Name} ({number})" };
                }).ToArray();
        }
        finally
        {
            Release(collection);
        }
    }

    private static string ReadName(IDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        try
        {
            var key = FriendlyName;
            store.GetValue(ref key, out var value);
            try
            {
                return (value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null)
                    ?? Get("AudioDevice");
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        finally
        {
            Release(store);
        }
    }

    public static IDevice OpenDevice(IDeviceEnumerator enumerator, AudioFlow flow, string id)
    {
        IDevice device;
        if (id.Length == 0)
            enumerator.GetDefaultAudioEndpoint(flow, 1, out device);
        else
            enumerator.GetDevice(id, out device);
        return device;
    }

    public static IAudioClient OpenClient(IDevice device, ushort channels)
    {
        var iid = typeof(IAudioClient).GUID;
        device.Activate(ref iid, 23, IntPtr.Zero, out object instance);
        var client = (IAudioClient)instance;
        try
        {
            var format = new WaveFormat
            {
                Format = 3,
                Channels = channels,
                SampleRate = 48000,
                BytesPerSecond = (uint)(48000 * channels * sizeof(float)),
                BlockAlign = (ushort)(channels * sizeof(float)),
                BitsPerSample = 32
            };
            const uint autoConvertPcm = 0x80000000;
            const uint defaultQuality = 0x08000000;
            const uint eventCallback = 0x00040000;
            client.Initialize(0, autoConvertPcm | defaultQuality | eventCallback, 1_000_000, 0,
                ref format, IntPtr.Zero);
            return client;
        }
        catch
        {
            Release(client);
            throw;
        }
    }

    public static T GetService<T>(IAudioClient client)
    {
        var iid = typeof(T).GUID;
        client.GetService(ref iid, out object instance);
        return (T)instance;
    }

    public static void Release(object? instance)
    {
        if (instance is not null)
            Marshal.ReleaseComObject(instance);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropertyValue value);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid Format;
    public uint Id;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyValue
{
    public ushort Type;
    private ushort reserved1, reserved2, reserved3;
    public IntPtr Pointer;
    private IntPtr additionalData;
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormat
{
    public ushort Format, Channels;
    public uint SampleRate, BytesPerSecond;
    public ushort BlockAlign, BitsPerSample, ExtraSize;
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceEnumerator
{
    void EnumAudioEndpoints(AudioFlow flow, uint mask, out IDeviceCollection collection);
    void GetDefaultAudioEndpoint(AudioFlow flow, int role, out IDevice device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceCollection
{
    void GetCount(out uint count);
    void Item(uint index, out IDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevice
{
    void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    void OpenPropertyStore(uint access, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    void GetCount(out uint count);
    void GetAt(uint index, out PropertyKey key);
    void GetValue(ref PropertyKey key, out PropertyValue value);
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    void Initialize(int shareMode, uint flags, long bufferTime, long period, ref WaveFormat format, IntPtr session);
    void GetBufferSize(out uint frames);
    void GetStreamLatency(out long latency);
    void GetCurrentPadding(out uint frames);
    void IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    void GetMixFormat(out IntPtr format);
    void GetDevicePeriod(out long defaultPeriod, out long minimum);
    void Start();
    void Stop();
    void Reset();
    void SetEventHandle(IntPtr handle);
    void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICaptureClient
{
    void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong timestamp);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRenderClient
{
    void GetBuffer(uint frames, out IntPtr data);
    void ReleaseBuffer(uint frames, uint flags);
}
