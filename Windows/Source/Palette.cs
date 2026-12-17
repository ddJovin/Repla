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
    public static void Apply(bool dark, bool modern = false) {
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
        r["UI"]=new System.Windows.Media.FontFamily(modern?"Segoe UI Variable Text, Segoe UI":"Tahoma, Segoe UI");
        r["Radius"]=new CornerRadius(modern?8:0);
        r["PageInset"]=modern?new Thickness(10,6,10,6):new Thickness(0);
        if(modern) {
            r["Panel"]=r["Band"]=r["Footer"]=r["Backdrop"]=View.Brush(dark?"#191D25":"#F1F4F9");
            r["Paper"]=View.Brush(dark?"#222833":"#FFFFFF");
            r["Ink"]=View.Brush(dark?"#F2F5FB":"#19253B");
            r["Line"]=View.Brush(dark?"#414B5D":"#D7DFEB");
            r["Hover"]=View.Brush(dark?"#344158":"#E0EBFC");
            r["Accent"]=View.Brush(dark?"#A8C9FF":"#315AAD");
        }
        foreach(Window w in Application.Current.Windows) Title(w);
    }
 }
}
