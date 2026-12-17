using System;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
namespace Repla {
 internal static class Palette {
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    public static bool Dark;
    public static void Title(Window window) {
        try {
            int value=Dark?1:0;
            IntPtr h=new WindowInteropHelper(window).Handle;
            if(h!=IntPtr.Zero && DwmSetWindowAttribute(h,20,ref value,4)!=0) DwmSetWindowAttribute(h,19,ref value,4);
        } catch (DllNotFoundException) {} catch (EntryPointNotFoundException) {}
    }
    public static void Apply(bool dark) {
        Dark=dark;
        var r=Application.Current.Resources;
        r["Ink"]=View.Brush(dark?"#ECECEC":"#181818");
        r["Muted"]=View.Brush(dark?"#B6B6B6":"#505050");
        r["Line"]=View.Brush(dark?"#515151":"#ABABAB");
        r["Accent"]=View.Brush(dark?"#92C8FA":"#15558A");
        r["Backdrop"]=View.Brush(dark?"#282828":"#F0F0F0");
        r["Panel"]=View.Brush(dark?"#292929":"#EFEFEF");
        r["Paper"]=View.Brush(dark?"#1B1B1B":"#FFFFFF");
        r["Band"]=View.Brush(dark?"#232323":"#FAFAFA");
        r["Footer"]=View.Brush(dark?"#202020":"#E5E5E5");
        r["Hint"]=View.Brush(dark?"#999999":"#777777");
        r["Hover"]=View.Brush(dark?"#354658":"#E3EFF6");
        r["Focus"]=View.Brush(dark?"#8AC5FF":"#166296");
        r["Fault"]=View.Brush(dark?"#FFA68A":"#A34E2E");
        foreach(Window w in Application.Current.Windows) Title(w);
    }
 }
}
