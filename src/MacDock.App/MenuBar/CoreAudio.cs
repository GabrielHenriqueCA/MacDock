using System.Runtime.InteropServices;

namespace MacDock.App.MenuBar;

/// <summary>
/// Volume da saída padrão pelo Core Audio (IAudioEndpointVolume), sem polling: o Windows chama
/// <see cref="IAudioEndpointVolumeCallback.OnNotify"/> a cada mudança e
/// <see cref="IMMNotificationClient.OnDefaultDeviceChanged"/> quando a saída padrão troca.
/// Os callbacks chegam em threads do sistema; <see cref="Changed"/> e <see cref="DefaultDeviceChanged"/>
/// são disparados lá e quem assina leva para a UI. As chamadas COM (Start, Rebind, Read) ficam na UI.
/// </summary>
internal sealed class VolumeMonitor : IDisposable
{
    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _endpoint;
    private readonly VolumeCallback _volumeCallback;
    private readonly DeviceCallback _deviceCallback;
    private bool _deviceCallbackRegistered;

    public VolumeMonitor()
    {
        _volumeCallback = new VolumeCallback(this);
        _deviceCallback = new DeviceCallback(this);
    }

    /// <summary>Volume (0 a 1), mudo e se existe uma saída de áudio.</summary>
    public event Action<float, bool, bool>? Changed;

    /// <summary>A saída padrão mudou (fone conectado etc.): chame <see cref="Rebind"/> na UI.</summary>
    public event Action? DefaultDeviceChanged;

    public void Start()
    {
        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            _deviceCallbackRegistered = _enumerator.RegisterEndpointNotificationCallback(_deviceCallback) == 0;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Write("Barra de menu: Core Audio indisponível: " + ex.Message);
            _enumerator = null;
        }
        Rebind();
    }

    /// <summary>Lê o estado atual (usado no início e depois de trocar a saída padrão).</summary>
    public (float Level, bool Muted, bool HasDevice) Read()
    {
        if (_endpoint == null) return (0, false, false);
        try
        {
            _endpoint.GetMasterVolumeLevelScalar(out float level);
            _endpoint.GetMute(out bool muted);
            return (level, muted, true);
        }
        catch (COMException)
        {
            return (0, false, false);
        }
    }

    public void Rebind()
    {
        Unbind();
        if (_enumerator == null) return;
        try
        {
            // eRender = 0, eMultimedia = 1 (a saída que o ícone do Windows mostra).
            if (_enumerator.GetDefaultAudioEndpoint(0, 1, out IMMDevice device) != 0 || device == null) return;
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            const uint CLSCTX_ALL = 0x17;
            device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object o);
            Marshal.ReleaseComObject(device);
            _endpoint = (IAudioEndpointVolume)o;
            _endpoint.RegisterControlChangeNotify(_volumeCallback);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // Sem saída de áudio (E_NOTFOUND): o ícone mostra "sem saída".
            _endpoint = null;
        }
    }

    private void Unbind()
    {
        if (_endpoint == null) return;
        try
        {
            _endpoint.UnregisterControlChangeNotify(_volumeCallback);
        }
        catch (COMException)
        {
        }
        Marshal.ReleaseComObject(_endpoint);
        _endpoint = null;
    }

    public void Dispose()
    {
        Unbind();
        if (_enumerator == null) return;
        if (_deviceCallbackRegistered)
        {
            try
            {
                _enumerator.UnregisterEndpointNotificationCallback(_deviceCallback);
            }
            catch (COMException)
            {
            }
        }
        Marshal.ReleaseComObject(_enumerator);
        _enumerator = null;
    }

    private sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        private readonly VolumeMonitor _owner;
        public VolumeCallback(VolumeMonitor owner) => _owner = owner;

        public int OnNotify(IntPtr data)
        {
            // AUDIO_VOLUME_NOTIFICATION_DATA: GUID (16) + BOOL bMuted (4) + float fMasterVolume (4).
            if (data == IntPtr.Zero) return 0;
            bool muted = Marshal.ReadInt32(data, 16) != 0;
            float level = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
            _owner.Changed?.Invoke(level, muted, true);
            return 0;
        }
    }

    private sealed class DeviceCallback : IMMNotificationClient
    {
        private readonly VolumeMonitor _owner;
        public DeviceCallback(VolumeMonitor owner) => _owner = owner;

        public int OnDeviceStateChanged(string deviceId, uint newState) => 0;
        public int OnDeviceAdded(string deviceId) => 0;
        public int OnDeviceRemoved(string deviceId) => 0;

        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
        {
            if (flow != 0 || role != 1) return 0; // só saída (render), papel multimídia
            // Não chamar Core Audio dentro do callback (a documentação proíbe bloquear aqui): só avisa.
            _owner.DefaultDeviceChanged?.Invoke();
            return 0;
        }

        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;
    }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorComObject
{
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid fmtid;
    public int pid;
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    void OpenPropertyStore(uint access, out IntPtr store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out uint state);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
}

[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(IntPtr notifyData);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
    void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
    void GetChannelCount(out uint count);
    void SetMasterVolumeLevel(float levelDb, ref Guid context);
    void SetMasterVolumeLevelScalar(float level, ref Guid context);
    void GetMasterVolumeLevel(out float levelDb);
    void GetMasterVolumeLevelScalar(out float level);
    void SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
    void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    void GetChannelVolumeLevel(uint channel, out float levelDb);
    void GetChannelVolumeLevelScalar(uint channel, out float level);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    void GetVolumeStepInfo(out uint step, out uint stepCount);
    void VolumeStepUp(ref Guid context);
    void VolumeStepDown(ref Guid context);
    void QueryHardwareSupport(out uint mask);
    void GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
}
