// Installe Wonder Vision dans Program Files, où seul un administrateur peut modifier l'app. Sert aussi de désinstallateur.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

static class Paquet
{
    static readonly string Programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static readonly string Menu = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
    static readonly string Bureau = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    static readonly RegistryKey Racine = Registry.LocalMachine;
    const string Cle = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WonderVision";

    public static readonly string Cible = Path.Combine(Programmes, "Wonder Vision");
    public static readonly string Exe = Path.Combine(Cible, "WonderVision.exe");
    static readonly string Outil = Path.Combine(Cible, "Desinstaller.exe");
    static readonly string Ffmpeg = Path.Combine(Cible, "ffmpeg.exe");
    static readonly string Fonds = Path.Combine(Cible, "fonds");
    static readonly string Reglages = Path.Combine(Cible, "reglages.json");
    static readonly string[] Raccourcis = { Path.Combine(Menu, "Wonder Vision.lnk"), Path.Combine(Bureau, "Wonder Vision.lnk") };
    static readonly string[] Trcc = { "TRCC", "USBLCDNEW", "USBLCD" };

    public static bool TrccOuvert { get { return Process.GetProcessesByName("TRCC").Length > 0; } }
    public static bool PilotePresent { get { using (var k = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO")) return k != null; } }

    public static void FermerTrcc()
    {
        foreach (string nom in Trcc) Lancer("taskkill.exe", "/f /t /im " + nom + ".exe");
    }

    static string Lancer(string exe, string args)
    {
        using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
        {
            string sortie = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return sortie;
        }
    }

    // Seulement l'app installée ici, avec les outils qu'elle a lancés.
    // maj : l'app vient de nous lancer et se ferme seule. Sans /t, qui nous arrêterait aussi.
    static void Arreter(bool maj = false)
    {
        foreach (var p in Process.GetProcessesByName("WonderVision"))
            try
            {
                if (!string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                if (maj && p.WaitForExit(10000)) continue;
                Lancer("taskkill.exe", (maj ? "/f /pid " : "/f /t /pid ") + p.Id);
                p.WaitForExit(5000);
            }
            catch (Exception) { } // vient de se fermer
    }

    public static void Installer(bool maj)
    {
        Arreter(maj);
        bool nouvelle = !File.Exists(Exe), premiere = !Directory.Exists(Fonds); // une mise à jour ne remet ni les fonds ni les raccourcis supprimés
        Directory.CreateDirectory(Fonds);
        var moi = Assembly.GetExecutingAssembly();
        foreach (string nom in moi.GetManifestResourceNames())
        {
            string fichier = Destination(nom, premiere);
            if (fichier == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(fichier));
            using (var brut = moi.GetManifestResourceStream(nom))
            using (var de = nom.EndsWith(".gz") ? new GZipStream(brut, CompressionMode.Decompress) : brut)
            using (var vers = File.Create(fichier)) de.CopyTo(vers);
        }
        if (!string.Equals(moi.Location, Outil, StringComparison.OrdinalIgnoreCase)) File.Copy(moi.Location, Outil, true);

        try // sans pilote, tout marche sauf la température du processeur : la dernière page le dit
        {
            string pilote = Path.Combine(Cible, "PawnIO_setup.exe");
            if (!PilotePresent) using (var p = Process.Start(new ProcessStartInfo(pilote, "-install -silent") { UseShellExecute = false })) p.WaitForExit(120000);
            File.Delete(pilote);
        }
        catch (Exception) { }

        if (nouvelle)
        {
            foreach (string r in Raccourcis) Raccourcir(r);
            try { Reprendre(); } catch (Exception) { } // l'app marche aussi sans les anciens réglages
        }

        using (var k = Racine.CreateSubKey(Cle))
        {
            k.SetValue("DisplayName", "Wonder Vision");
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("DisplayVersion", moi.GetName().Version.ToString(3));
            k.SetValue("InstallLocation", Cible);
            k.SetValue("UninstallString", "\"" + Outil + "\" /desinstaller");
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
        }
    }

    static string Destination(string nom, bool premiere)
    {
        if (nom == "app") return Exe;
        if (nom == "app.config") return Exe + ".config";
        if (nom == "ffmpeg.gz") return Ffmpeg;
        if (nom == "PawnIO_setup.exe" || nom.StartsWith("capteurs/") || nom.StartsWith("licences/") || nom.StartsWith("fonds/") && premiere)
            return Path.Combine(Cible, nom.Replace('/', '\\'));
        return null;
    }

    static void Raccourcir(string fichier)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        object lien = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { fichier });
        lien.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, lien, new object[] { Exe });
        lien.GetType().InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lien, new object[] { Cible });
        lien.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, lien, null);
    }

    // Une copie de l'app rangée ailleurs démarrait avec Windows : on reprend ses images, ses réglages et son démarrage. Elle n'est pas modifiée.
    static void Reprendre()
    {
        string xml = Lancer("schtasks.exe", "/query /tn WonderVision /xml");
        var m = System.Text.RegularExpressions.Regex.Match(xml, "<Command>\"?([^<\"]+)\"?</Command>");
        if (!m.Success) return;
        string ancienExe = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), ancien = Path.GetDirectoryName(ancienExe);
        if (string.Equals(ancien, Cible, StringComparison.OrdinalIgnoreCase)) return;
        string reglages = Path.Combine(ancien, "reglages.json"), fonds = Path.Combine(ancien, "fonds");
        if (File.Exists(reglages) && !File.Exists(Reglages)) File.Copy(reglages, Reglages);
        if (Directory.Exists(fonds))
            foreach (string f in Directory.GetFiles(fonds))
                if (!File.Exists(Path.Combine(Fonds, Path.GetFileName(f)))) File.Copy(f, Path.Combine(Fonds, Path.GetFileName(f)));
        string tache = Path.Combine(Cible, "tache.xml");
        File.WriteAllText(tache, xml.Trim().Replace(m.Value, "<Command>\"" + Exe + "\"</Command>"), System.Text.Encoding.Unicode);
        Lancer("schtasks.exe", "/create /f /tn WonderVision /xml \"" + tache + "\"");
        File.Delete(tache);
    }

    public static void Desinstaller(bool garder)
    {
        Arreter();
        // La tâche peut appartenir à une copie de l'app rangée ailleurs.
        if (Lancer("schtasks.exe", "/query /tn WonderVision /xml").IndexOf(Exe, StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Lancer("schtasks.exe", "/delete /f /tn WonderVision");
            Lancer("schtasks.exe", "/change /tn TRCCAppStartup /enable");
        }
        foreach (string r in Raccourcis) File.Delete(r);
        Racine.DeleteSubKeyTree(Cle, false);
        File.Delete(Exe);
        foreach (string f in new[] { Ffmpeg, Path.Combine(Cible, "PawnIO_setup.exe"), Exe + ".config", Path.Combine(Cible, "maj.exe") }) File.Delete(f);
        File.Delete(Path.Combine(Cible, "journal.txt"));
        foreach (string d in new[] { "vignettes", "capteurs", "licences" })
            if (Directory.Exists(Path.Combine(Cible, d))) Directory.Delete(Path.Combine(Cible, d), true);
        if (!garder)
        {
            File.Delete(Reglages);
            if (Directory.Exists(Fonds)) Directory.Delete(Fonds, true);
        }
        // Un programme ne peut pas s'effacer lui-même. Rien si l'app a été réinstallée entre-temps ; rd sans /s : le dossier ne part que s'il est vide.
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & if not exist \"" + Exe + "\" (del \"" + Outil + "\" & rd \"" + Cible + "\")")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
    }
}

public static class Installateur
{
    const string Xaml = @"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
  Title='Wonder Vision' Width='460' SizeToContent='Height' ResizeMode='NoResize' WindowStartupLocation='CenterScreen' Background='{fond}' Foreground='{texte}' FontFamily='Segoe UI Variable Text, Segoe UI' FontSize='14'>
  <Window.Resources>
    <Style TargetType='Button'>
      <Setter Property='Foreground' Value='{texte}'/><Setter Property='Background' Value='{carte}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='B' Background='{TemplateBinding Background}' CornerRadius='8' Padding='18,9' BorderThickness='2' BorderBrush='Transparent'><ContentPresenter HorizontalAlignment='Center'/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Opacity' Value='0.88'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='{texte}'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter TargetName='B' Property='Opacity' Value='0.5'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
  </Window.Resources>
  <StackPanel Margin='32,28,32,28'>
    <Image x:Name='Icone' Width='72' Height='72'/>
    <TextBlock x:Name='Titre' FontSize='22' FontWeight='SemiBold' TextAlignment='Center' TextWrapping='Wrap' Margin='0,16,0,8'/>
    <TextBlock x:Name='Texte' TextAlignment='Center' TextWrapping='Wrap' Foreground='{discret}' AutomationProperties.LiveSetting='Polite'/>
    <CheckBox x:Name='Garder' Visibility='Collapsed' IsChecked='True' HorizontalAlignment='Center' Margin='0,18,0,0' Foreground='{texte}' Content='Garder mes images et mes réglages'/>
    <StackPanel Orientation='Horizontal' HorizontalAlignment='Center' Margin='0,24,0,0'>
      <Button x:Name='Non' Content='Annuler' Margin='0,0,12,0' IsCancel='True'/>
      <Button x:Name='Oui' IsDefault='True' Background='#0066CC' Foreground='White'/>
    </StackPanel>
  </StackPanel>
</Window>";

    static Window f;
    static Action suite;

    static void Page(string titre, string texte, string oui, Action action, string non = "Annuler")
    {
        ((TextBlock)f.FindName("Titre")).Text = titre;
        ((TextBlock)f.FindName("Texte")).Text = texte;
        var b = (Button)f.FindName("Oui");
        b.Content = oui;
        b.IsEnabled = action != null;
        suite = action;
        var n = (Button)f.FindName("Non");
        n.Content = non;
        n.Visibility = non == null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal static void Accueil()
    {
        Page("Installer Wonder Vision", "Pour l'écran LCD du Thermalright Wonder Vision 360.\n\nImportant : fermez TRCC, ou désinstallez-le. Les deux apps ne peuvent pas utiliser l'écran en même temps.\n\nPour lire la température du processeur, le pilote open source PawnIO sera aussi installé.", "Installer", () =>
        {
            if (Paquet.TrccOuvert) Page("TRCC est ouvert", "Il faut le fermer pour que Wonder Vision puisse utiliser l'écran. TRCC ne sera pas désinstallé.", "Fermer TRCC", async () =>
            {
                Page("Fermeture de TRCC…", "", "Fermer TRCC", null, null);
                await Faire(Paquet.FermerTrcc, () => Poser(false), Accueil);
            });
            else Poser(false);
        });
    }

    internal static async void Poser(bool maj)
    {
        Page(maj ? "Mise à jour…" : "Installation…", "Quelques secondes suffisent.", "Installer", null, null);
        await Faire(() => Paquet.Installer(maj), () =>
        {
            if (maj) { Ouvrir(); return; }
            Page("C'est installé", "Wonder Vision est sur votre bureau et dans le menu Démarrer.\n\nActivez « Démarrer avec Windows » dans l'app : TRCC ne se lancera plus au démarrage."
                + (Paquet.PilotePresent ? "" : "\n\nLe pilote PawnIO n'a pas pu être installé : la température du processeur affichera « -- »."), "Ouvrir", Ouvrir, "Fermer");
        }, () => Poser(maj));
    }

    static void Ouvrir() { Process.Start(Paquet.Exe); f.Close(); }

    internal static void Retrait()
    {
        var garder = (CheckBox)f.FindName("Garder");
        garder.Visibility = Visibility.Visible;
        Page("Désinstaller Wonder Vision ?", "Si TRCC est installé et que Wonder Vision l'avait remplacé, il reprendra sa place au démarrage de Windows.", "Désinstaller", async () =>
        {
            bool g = garder.IsChecked == true;
            garder.Visibility = Visibility.Collapsed;
            Page("Désinstallation…", "", "Désinstaller", null, null);
            await Faire(() => Paquet.Desinstaller(g), () => Page("C'est désinstallé", (g ? "Vos images et réglages sont restés dans " + Paquet.Cible + "." : "Vos images et réglages ont été retirés.") + "\n\nLe pilote PawnIO reste installé, car d'autres apps peuvent s'en servir. Vous pouvez le retirer dans les Paramètres Windows.", "Fermer", f.Close, null), Retrait);
        });
    }

    static async Task Faire(Action travail, Action fini, Action reprendre)
    {
        string erreur = null;
        try { await Task.Run(travail); } catch (Exception e) { erreur = e.Message; }
        if (erreur == null) fini(); else Page("Ça n'a pas marché", erreur, "Réessayer", reprendre);
    }

    internal static Window Creer()
    {
        object clair = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        bool sombre = clair is int && (int)clair == 0;
        f = (Window)XamlReader.Parse(Xaml.Replace("{fond}", sombre ? "#161618" : "#F5F5F7").Replace("{carte}", sombre ? "#38383C" : "#E3E3E8")
            .Replace("{texte}", sombre ? "#F5F5F7" : "#1D1D1F").Replace("{discret}", sombre ? "#A1A1A6" : "#6A6A6F"));
        var icone = BitmapDecoder.Create(Assembly.GetExecutingAssembly().GetManifestResourceStream("wonder.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        f.Icon = ((Image)f.FindName("Icone")).Source = icone.Frames.OrderBy(i => i.PixelWidth).Last();
        ((Button)f.FindName("Oui")).Click += (s, e) => { if (suite != null) suite(); };
        ((Button)f.FindName("Non")).Click += (s, e) => f.Close();
        return f;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        Creer();
        if (args.Contains("/desinstaller")) Retrait(); else if (args.Contains("/maj")) Poser(true); else Accueil();
        new Application().Run(f);
    }
}
