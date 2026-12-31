Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool LogonUserW(string u, string d, string p, int type, int prov, out IntPtr t);
  [DllImport("advapi32.dll", SetLastError=true)] public static extern bool ImpersonateLoggedOnUser(IntPtr t);
  [DllImport("advapi32.dll", SetLastError=true)] public static extern bool RevertToSelf();
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct NR { public int Scope, Type, DisplayType, Usage; public string Local, Remote, Comment, Provider; }
  [DllImport("mpr.dll", CharSet=CharSet.Unicode)] public static extern int WNetAddConnection2W(ref NR r, string p, string u, int f);
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern IntPtr OpenSCManagerW(string m, string d, int a);
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] public static extern int RegConnectRegistryW(string m, IntPtr h, out IntPtr k);
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] public static extern int RegOpenKeyExW(IntPtr k, string s, int o, int a, out IntPtr r);
  [DllImport("advapi32.dll")] public static extern int RegCloseKey(IntPtr k);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern int GetFileAttributesW(string p);
  [DllImport("netapi32.dll", CharSet=CharSet.Unicode)] public static extern int NetUserSetInfo(string s, string u, int l, ref IntPtr i, out int e);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct SI { public int cb; public string a,b,c; public int d,e,f,g,h,i,j,k; public short l,m; public IntPtr n,o,p,q; }
  [StructLayout(LayoutKind.Sequential)] public struct PI { public IntPtr P,T; public int Pid,Tid; }
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool CreateProcessWithLogonW(string u, string d, string p, int flags, string app, StringBuilder cmd, int cf, IntPtr env, string dir, ref SI si, out PI pi);
  [DllImport("kernel32.dll")] public static extern int WaitForSingleObject(IntPtr h, int ms);
  [DllImport("kernel32.dll")] public static extern bool GetExitCodeProcess(IntPtr h, out int c);
  public static int Connect(string share, string user, string pw) { var r = new NR { Type = 0, Remote = share }; return WNetAddConnection2W(ref r, pw, user, 0); }
  public static string Reach(string host) {
    var s = "";
    int a = GetFileAttributesW(@"\\" + host + @"\ADMIN$\Temp"); s += "ADMIN$=" + (a == -1 ? Marshal.GetLastWin32Error() : 0);
    IntPtr m = OpenSCManagerW(@"\\" + host, null, 3); s += " SCM(create)=" + (m == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0);
    IntPtr k, j; int c = RegConnectRegistryW(@"\\" + host, new IntPtr(unchecked((int)0x80000002)), out k); s += " REG(connect)=" + c;
    if (c == 0) { c = RegOpenKeyExW(k, "SOFTWARE", 0, 0x20006, out j); s += " REG(write)=" + c; if (c == 0) RegCloseKey(j); RegCloseKey(k); }
    IntPtr text = Marshal.StringToCoTaskMemUni("x"); int e; int n = NetUserSetInfo(@"\\" + host, "nobody-here", 1003, ref text, out e); s += " SAM=" + n + (n == 2221 ? "(ok)" : "");
    return s;
  }
  public static string As(string host, string dom, string user, string pw, string explicitUser, string explicitPw) {
    IntPtr t; if (!LogonUserW(user, dom, pw, 9, 3, out t)) return "logon " + Marshal.GetLastWin32Error();
    if (!ImpersonateLoggedOnUser(t)) return "imp " + Marshal.GetLastWin32Error();
    try { var s = ""; if (explicitUser != null) s = "connect=" + Connect(@"\\" + host + @"\IPC$", explicitUser, explicitPw) + " "; return s + Reach(host); } finally { RevertToSelf(); }
  }
  public static int Start(string u, string d, string p, int flags, string line) {
    var si = new SI(); si.cb = Marshal.SizeOf(typeof(SI)); PI pi;
    if (!CreateProcessWithLogonW(u, d, p, flags, null, new StringBuilder(line), 0x08000000, IntPtr.Zero, @"C:\probe", ref si, out pi)) return -Marshal.GetLastWin32Error();
    int c; if (WaitForSingleObject(pi.P, 120000) != 0) return 99999; GetExitCodeProcess(pi.P, out c); return c;
  }
}
'@
