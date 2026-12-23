// Pilote de l'écran USBDISPLAY (VID 87AD / PID 70DB), par WinUSB. Protocole :
//   init  : écrire 64 o {12 34 56 78, 0..., [56]=1} sur EP 0x01, lire 1024 o sur EP 0x81
//   image : en-tête 64 o {12 34 56 78, [4]=2, [8]=largeur, [12]=hauteur, [56]=2, [60]=taille} + JPEG
//           si (64+taille) % 512 == 0, envoyer un paquet vide derrière.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class Lcd
{
    internal static readonly Guid IfGuid = new Guid("1D4B2365-4749-48EA-B38A-7C6FDDDD7E26");

}

sealed class Device : IDisposable
{
    const byte EpOut = 0x01, EpIn = 0x81;
    SafeFileHandle file;
    IntPtr usb;
    static readonly ImageCodecInfo JpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    public static Device Open()
    {
        string path = Native.FindDevicePath(Lcd.IfGuid);
        if (path == null) throw new Exception("écran 87AD:70DB introuvable (branché ? pilote WinUSB ?)");
        var d = new Device();
        d.file = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000080, IntPtr.Zero);
        if (d.file.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "ouverture impossible (TRCC est-il encore lancé ?)");
        if (!Native.WinUsb_Initialize(d.file, out d.usb)) throw new Win32Exception();
        uint timeout = 1000;
        Native.WinUsb_SetPipePolicy(d.usb, EpOut, 3, 4, ref timeout);
        Native.WinUsb_SetPipePolicy(d.usb, EpIn, 3, 4, ref timeout);
        return d;
    }

    public byte[] Handshake()
    {
        var cmd = new byte[64];
        Header(cmd, 0, 0, 0, 1, 0);
        Write(cmd, cmd.Length);
        Thread.Sleep(200);
        var resp = new byte[1024];
        uint n;
        if (!Native.WinUsb_ReadPipe(usb, EpIn, resp, (uint)resp.Length, out n, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "pas de réponse à l'init");
        if (resp[24] == 0) throw new Exception("réponse d'init invalide");
        return resp;
    }

    // 87AD:70DB est commun à plusieurs modèles : la réponse à l'init dit lequel (octet 24 : modèle, 36 : variante).
    internal static bool Est1600x720(byte[] r) { return r[24] == 63 || r[24] == 64 || r[24] == 1 && r[36] == 48; }

    public int Rotation; // degrés, l'écran est monté tête en bas par défaut
    static readonly RotateFlipType[] Rot = { RotateFlipType.RotateNoneFlipNone, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate270FlipNone };

    readonly MemoryStream tampon = new MemoryStream(); // gardé d'une image à l'autre, et pour Renvoyer

    // Tourne src sur place : l'appelant redessine tout avant l'envoi suivant.
    public void SendJpeg(Bitmap src, long quality = 90)
    {
        src.RotateFlip(Rot[(Rotation / 90) & 3]);
        tampon.SetLength(0);
        tampon.Write(new byte[64], 0, 64);
        using (var p = new EncoderParameters(1))
        {
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
            src.Save(tampon, JpegCodec, p);
        }
        Header(tampon.GetBuffer(), 2, src.Width, src.Height, 2, (int)tampon.Length - 64);
        Renvoyer();
    }

    // Même image que la dernière fois, sans la recompresser.
    public void Renvoyer()
    {
        int len = (int)tampon.Length;
        Write(tampon.GetBuffer(), len);
        if (len % 512 == 0) Write(tampon.GetBuffer(), 0);
    }

    static void Header(byte[] b, int type, int w, int h, int cmd, int size)
    {
        Array.Clear(b, 0, 64);
        b[0] = 0x12; b[1] = 0x34; b[2] = 0x56; b[3] = 0x78;
        BitConverter.GetBytes(type).CopyTo(b, 4);
        BitConverter.GetBytes(w).CopyTo(b, 8);
        BitConverter.GetBytes(h).CopyTo(b, 12);
        BitConverter.GetBytes(cmd).CopyTo(b, 56);
        BitConverter.GetBytes(size).CopyTo(b, 60);
    }

    void Write(byte[] b, int len)
    {
        uint n;
        if (!Native.WinUsb_WritePipe(usb, EpOut, b, (uint)len, out n, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "envoi USB échoué");
    }

    public void Dispose()
    {
        if (usb != IntPtr.Zero) Native.WinUsb_Free(usb);
        if (file != null) file.Dispose();
    }
}

static class Dashboard
{
    internal static readonly string Ffmpeg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
    internal const int Fps = 20;

    // Cadre d'une valeur centrée sur (cx, cy), ramené dans l'écran. size : hauteur du chiffre, en fraction de la hauteur de l'écran.
    internal static RectangleF ValueBox(Graphics g, int w, int h, string label, string text, float size, float cx, float cy, string font = "Segoe UI", FontStyle style = FontStyle.Bold)
    {
        float s = h * size, bw, bh = s * (label == null ? 0.8f : 1.25f);
        using (var big = new Font(font, s, style, GraphicsUnit.Pixel))
        using (var small = new Font(font, s * 0.27f, style, GraphicsUnit.Pixel))
            bw = Math.Max(g.MeasureString(text, big, PointF.Empty, StringFormat.GenericTypographic).Width,
                label == null ? 0 : g.MeasureString(label, small, PointF.Empty, StringFormat.GenericTypographic).Width);
        return new RectangleF(Math.Max(0, Math.Min(w - bw, cx - bw / 2)), Math.Max(0, Math.Min(h - bh, cy - bh / 2)), bw, bh);
    }

    internal static void DrawValue(Graphics g, int h, string label, string text, Color c, float size, RectangleF box, string font = "Segoe UI", FontStyle style = FontStyle.Bold)
    {
        float s = h * size, x = box.X + box.Width / 2, y = box.Bottom - s * 0.44f, up = s * 0.73f;
        using (var big = new Font(font, s, style, GraphicsUnit.Pixel))
        using (var small = new Font(font, s * 0.27f, style, GraphicsUnit.Pixel))
        using (var shadow = new SolidBrush(Color.FromArgb(160, 0, 0, 0)))
        using (var color = new SolidBrush(c))
        // GenericTypographic retire la marge que GDI+ ajoute autour du texte.
        using (var f = (StringFormat)StringFormat.GenericTypographic.Clone())
        {
            f.Alignment = f.LineAlignment = StringAlignment.Center;
            g.DrawString(text, big, shadow, x + 4, y + 4, f);
            g.DrawString(text, big, color, x, y, f);
            if (label == null) return;
            g.DrawString(label, small, shadow, x + 2, y - up + 2, f);
            g.DrawString(label, small, color, x, y - up, f);
        }
    }

    // Vert jusqu'à 60 °C, orange jusqu'à 80 °C, rouge au-delà (le 9850X3D bride vers 95 °C).
    internal static Color TempColor(float t)
    {
        if (float.IsNaN(t)) return Color.White;
        if (t < 60) return Color.FromArgb(80, 230, 120);
        if (t < 80) return Color.FromArgb(255, 170, 40);
        return Color.FromArgb(255, 60, 50);
    }

    internal static bool Fixe(string file)
    {
        return new[] { ".jpg", ".jpeg", ".png", ".bmp", ".webp", "" }.Contains(Path.GetExtension(file).ToLowerInvariant());
    }

    // ffmpeg décode vidéo ou image (y compris .webp) en boucle, recadrée pour remplir l'écran, en BGR brut.
    internal static Process Frames(string file, int w, int h)
    {
        string vf = string.Format("scale={0}:{1}:force_original_aspect_ratio=increase,crop={0}:{1},fps={2}", w, h, Fps);
        if (!File.Exists(Ffmpeg)) throw new Exception("ffmpeg.exe introuvable. Réinstallez l'app.");
        string loop = Fixe(file) ? "-loop 1" : "-stream_loop -1";
        var p = Process.Start(new ProcessStartInfo(Ffmpeg,
            string.Format("-v error -threads 2 -re {0} -i \"{1}\" -vf {2} -an -f rawvideo -pix_fmt bgr24 -", loop, file, vf))
        { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
        EventHandler fin = (s, e) => { try { p.Kill(); } catch { } };
        AppDomain.CurrentDomain.ProcessExit += fin;
        p.Disposed += (s, e) => AppDomain.CurrentDomain.ProcessExit -= fin; // sinon chaque fond changé resterait en mémoire
        return p;
    }

    internal static bool ReadFully(Stream s, byte[] buf)
    {
        for (int got = 0, r; got < buf.Length; got += r)
            if ((r = s.Read(buf, got, buf.Length - got)) <= 0) return false;
        return true;
    }

    internal static void CopyInto(Bitmap bmp, byte[] raw)
    {
        var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        int row = bmp.Width * 3;
        for (int y = 0; y < bmp.Height; y++) Marshal.Copy(raw, y * row, d.Scan0 + y * d.Stride, row);
        bmp.UnlockBits(d);
    }
}

// Fond actuel de Lively Wallpaper sur l'écran principal, sinon le fond d'écran Windows.
static class Wallpaper
{
    static readonly string Lively = Environment.ExpandEnvironmentVariables(
        @"%LOCALAPPDATA%\Packages\12030rocksdanister.LivelyWallpaper_97hta09mmv6hy\LocalCache\Local\Lively Wallpaper");

    public static string Current()
    {
        try
        {
            var js = new System.Web.Script.Serialization.JavaScriptSerializer();
            var layout = js.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(Path.Combine(Lively, "WallpaperLayout.json")));
            foreach (var e in layout)
            {
                var screen = (Dictionary<string, object>)e["LivelyScreen"];
                if (!(bool)screen["IsPrimary"]) continue;
                // Lively (version Store) range sa bibliothèque dans LocalCache, mais enregistre le chemin "virtuel" %LOCALAPPDATA%\Lively Wallpaper.
                string dir = ((string)e["LivelyInfoPath"]).Replace(
                    Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Lively Wallpaper"), Lively);
                var info = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(dir, "LivelyInfo.json")));
                string f = (string)info["FileName"];
                string path = info.ContainsKey("IsAbsolutePath") && (bool)info["IsAbsolutePath"] ? f : Path.Combine(dir, f);
                if (File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() != ".html") return path;
            }
        }
        catch (Exception ex) { Console.Error.WriteLine("Lively illisible : " + ex.Message); }
        string win = Environment.ExpandEnvironmentVariables(@"%APPDATA%\Microsoft\Windows\Themes\TranscodedWallpaper");
        return File.Exists(win) ? win : null;
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr info);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_Initialize(SafeFileHandle h, out IntPtr usb);
    [DllImport("winusb.dll")]
    public static extern bool WinUsb_Free(IntPtr usb);
    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_WritePipe(IntPtr usb, byte pipe, byte[] buf, uint len, out uint sent, IntPtr ov);
    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_ReadPipe(IntPtr usb, byte pipe, byte[] buf, uint len, out uint read, IntPtr ov);
    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_SetPipePolicy(IntPtr usb, byte pipe, uint policy, uint len, ref uint value);

    public static string FindDevicePath(Guid g)
    {
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        try
        {
            var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
            if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, 0, ref d)) return null;
            int size;
            SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out size, IntPtr.Zero);
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6); // cbSize de SP_DEVICE_INTERFACE_DETAIL_DATA_W
                if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, size, out size, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(buf + 4);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }
}
