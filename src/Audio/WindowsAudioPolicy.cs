using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace MaysaPad;

internal interface IAudioPolicy
{
    string? Read(bool capture, Role role);
    AudioDevice? Find(bool capture, string id);
    bool Select(string id, Role role);
}

// Core Audio exposes a public reader for each role. The desktop policy
// setter is not a supported public API. Keep it optional and verify writes
// through the public reader. Never edit the audio registry as a fallback.
internal sealed class WindowsAudioPolicy : IAudioPolicy
{
    public string? Read(bool capture, Role role)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(capture ? DataFlow.Capture : DataFlow.Render,role);
            return device.ID;
        }
        catch (Exception) { return null; }
    }

    public AudioDevice? Find(bool capture, string id)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDevice(id);
            if (device.State != DeviceState.Active ||
                device.DataFlow != (capture ? DataFlow.Capture : DataFlow.Render)) return null;
            var name = device.FriendlyName;
            return new AudioDevice(device.ID, name,
                AudioEngine.IsCableName(name) || AudioEngine.IsCableName(device.DeviceFriendlyName), false);
        }
        catch (Exception) { return null; }
    }

    public bool Select(string id, Role role) => Invoke(id, role);

    // QueryInterface without selecting an endpoint, used in read-only QA.
    internal static bool Available() => Invoke(null, Role.Console);
    static bool Invoke(string? id, Role role)
    {
        object? client = null;
        try
        {
            client = new PolicyClient();
            var policy = (IPolicyConfig)client;
            return id == null || policy.SetDefaultEndpoint(id, role) == 0;
        }
        catch (Exception) { return false; }
        finally
        {
            if (client != null && Marshal.IsComObject(client)) Marshal.ReleaseComObject(client);
        }
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    class PolicyClient { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        // Native vtable order. Only SetDefaultEndpoint is called.
        [PreserveSig] int GetMixFormat(nint name,nint format);
        [PreserveSig] int GetDeviceFormat(nint name,int useDefault,nint format);
        [PreserveSig] int ResetDeviceFormat(nint name);
        [PreserveSig] int SetDeviceFormat(nint name,nint format,nint mix);
        [PreserveSig] int GetProcessingPeriod(nint name,int useDefault,nint normal,nint minimum);
        [PreserveSig] int SetProcessingPeriod(nint name,nint period);
        [PreserveSig] int GetShareMode(nint name,nint mode);
        [PreserveSig] int SetShareMode(nint name,nint mode);
        [PreserveSig] int GetPropertyValue(nint name,int fx,nint key,nint value);
        [PreserveSig] int SetPropertyValue(nint name,int fx,nint key,nint value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
    }
}
