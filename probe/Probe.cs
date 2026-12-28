using System; using System.Collections.Generic; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using System.Text; using System.Threading; using System.IO;
using System.Windows.Automation;
public static class P {
  public static HashSet<IntPtr> Windows(){ var s=new HashSet<IntPtr>(); EnumWindows((w,_)=>{ if(IsWindowVisible(w)&&Title(w).Length>0&&!Title(w).EndsWith("wsl.exe"))s.Add(w); return true;},IntPtr.Zero); return s; }
  public static string Title(IntPtr w){ var t=new StringBuilder(300); GetWindowText(w,t,300); return t.ToString(); }
  public static string[] Labels(IntPtr window){ var texts=new List<string>();
    EnumChildWindows(window,(c,_)=>{ var t=new StringBuilder(400); IntPtr r; if(SendMessageTimeout(c,0x000D,(IntPtr)t.Capacity,t,2,500,out r)!=IntPtr.Zero&&t.Length>0)texts.Add(t.ToString()); return true;},IntPtr.Zero);
    return texts.Distinct().ToArray(); }
  public static string[] Tree(IntPtr window){ var r=new List<string>(); try{ var root=AutomationElement.FromHandle(window);
      foreach(AutomationElement e in root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TreeItem))) { r.Add(e.Current.Name); if(r.Count>15)break; } }catch(Exception e){r.Add("uia "+e.GetType().Name);} return r.ToArray(); }
  public static Process Start(string user,string domain,string password,string file,string[] args,IDictionary<string,string> env,bool hidden,bool redirect){
    var s=new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory};
    if(args.Length>0&&args[0]=="raw") s.Arguments=args[1]; else foreach(var a in args) s.ArgumentList.Add(a);
    if(user!=null){ s.UserName=user; s.Domain=domain; s.PasswordInClearText=password; s.UseCredentialsForNetworkingOnly=true; }
    if(env!=null) foreach(var e in env) s.Environment[e.Key]=e.Value;
    if(hidden) s.WindowStyle=ProcessWindowStyle.Hidden;
    if(redirect){ s.RedirectStandardInput=true; s.RedirectStandardError=true; s.RedirectStandardOutput=true; }
    return Process.Start(s); }
  public static void Close(IntPtr w){ PostMessage(w,0x0010,IntPtr.Zero,IntPtr.Zero); }
  delegate bool V(IntPtr w, IntPtr d);
  [DllImport("user32.dll")] static extern bool EnumWindows(V v, IntPtr d);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, V v, IntPtr d);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr w,uint m,IntPtr s,StringBuilder t,uint f,uint ms,out IntPtr r);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,StringBuilder t,int n);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w,uint m,IntPtr a,IntPtr b);
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] public struct NR{ public int Scope,Type,DisplayType,Usage; public string Local,Remote,Comment,Provider; }
  [DllImport("mpr.dll",CharSet=CharSet.Unicode)] static extern int WNetAddConnection2(ref NR r,string p,string u,int f);
  [DllImport("mpr.dll",CharSet=CharSet.Unicode)] static extern int WNetCancelConnection2(string n,int f,bool force);
  public static int Connect(string share,string user,string pw){ var r=new NR{Type=1,Remote=share}; return WNetAddConnection2(ref r,pw,user,4); }
  public static int Disconnect(string share){ return WNetCancelConnection2(share,0,false); }
}
