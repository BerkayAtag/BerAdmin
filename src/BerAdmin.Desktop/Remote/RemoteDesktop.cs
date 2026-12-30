using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BerAdmin.Desktop;

/// <summary>What the control reports. The numbers are Windows' own.</summary>
[ComVisible(true), Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IRemoteDesktopEvents
{
    [DispId(2)] void OnConnected();
    [DispId(3)] void OnLoginComplete();
    [DispId(4)] void OnDisconnected(int reason);
    [DispId(10)] void OnFatalError(int code);
}

/// <summary>
/// Windows' own Remote Desktop control, the one that mstsc.exe shows as well. It comes with Windows and is asked for by
/// name, so BerAdmin brings no part of it.
/// </summary>
internal sealed class RemoteDesktopControl : AxHost
{
    /// <summary>Of Windows 10 and later, and of Windows 8.1. See "IMsRdpClient10" on Microsoft Learn.</summary>
    private static readonly string[] Versions = ["A0C63C30-F08D-4AB4-907C-34905D770C7D", "8B918B82-7985-4C24-89DF-C33AD2BBFBCD"];
    private ConnectionPointCookie? listening;

    private RemoteDesktopControl(string version) : base(version) { }

    /// <exception cref="COMException">This Windows has no such control.</exception>
    public static string Version()
    {
        foreach (var version in Versions)
            if (Type.GetTypeFromCLSID(new Guid(version)) is { } type)
                try { Marshal.FinalReleaseComObject(Activator.CreateInstance(type)!); return version; }
                catch (COMException) { /* An older Windows. */ }
        throw new COMException("mstscax.dll", unchecked((int)0x80040154));
    }

    public static RemoteDesktopControl Create() => new(Version());

    /// <summary>Its properties and methods, asked for by name.</summary>
    public dynamic Client => GetOcx()!;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public IRemoteDesktopEvents? Listener { get; set; }

    protected override void CreateSink()
    {
        try { listening = new(GetOcx()!, new Sink(this), typeof(IRemoteDesktopEvents)); }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException) { listening = null; }
    }
    /// <summary>For checks: the control can tell what happens to the connection.</summary>
    public bool Listens => listening is not null;

    protected override void DetachSink()
    {
        listening?.Disconnect();
        listening = null;
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Sink(object owner) : IRemoteDesktopEvents
    {
        private IRemoteDesktopEvents? To => ((RemoteDesktopControl)owner).Listener;
        public void OnConnected() => To?.OnConnected();
        public void OnLoginComplete() => To?.OnLoginComplete();
        public void OnDisconnected(int reason) => To?.OnDisconnected(reason);
        public void OnFatalError(int code) => To?.OnFatalError(code);
    }
}
