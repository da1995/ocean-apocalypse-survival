Add-Type @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public static class WinCapture {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
  public static void Capture(IntPtr hWnd, string path) {
    RECT r; if(!GetWindowRect(hWnd,out r)) throw new Exception("GetWindowRect failed");
    int w=r.Right-r.Left, h=r.Bottom-r.Top;
    using(var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb)) {
      using(var g=Graphics.FromImage(bmp)) { var dc=g.GetHdc(); try { PrintWindow(hWnd,dc,2); } finally { g.ReleaseHdc(dc); } }
      bmp.Save(path, ImageFormat.Png);
    }
  }
}
"@
