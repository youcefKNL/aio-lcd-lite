// Thermalright Wonder Vision : interface du moteur Lcd.cs. Seul accès à internet : MiseAJour.cs.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Gdi = System.Drawing;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

public class Reglages
{
    static readonly string Fichier = Path.Combine(App.Dossier, "reglages.json");
    public const string Lively = "", ModeAlbum = "*album"; // valeurs spéciales de Fond ; "*" est interdit dans un nom de fichier
    public string Fond = Lively; // sinon, nom de fichier dans "fonds"
    public List<Donnee> Donnees;
    public List<string> Album = new List<string>(); // chemins des photos, laissées à leur place
    public string Transition = "Hasard";
    public double Duree = 8; // secondes par photo
    public bool AlbumReplie;
    public string Theme = "Auto"; // ou "Clair", "Sombre"
    public string MajRefusee; // version à ne plus proposer

    public static Reglages Lire()
    {
        Reglages r = null;
        try { r = new JavaScriptSerializer().Deserialize<Reglages>(File.ReadAllText(Fichier)); }
        catch (Exception) { } // absent ou abîmé : réglages d'origine
        r = r ?? new Reglages();
        if (r.Fond != ModeAlbum) try { r.Fond = Path.GetFileName(r.Fond ?? Lively); } catch (ArgumentException) { r.Fond = Lively; }
        r.Donnees = (r.Donnees ?? new List<Donnee> { new Donnee { Id = "cpu-temp", X = 1600, Taille = 0.26 } })
            .Where(d => d != null && Mesure.Trouver(d.Id) != null).GroupBy(d => d.Id).Select(d => d.First()).ToList();
        foreach (var d in r.Donnees)
        {
            d.Taille = Math.Max(0.05, Math.Min(0.6, d.Taille));
            d.X = Math.Max(0, Math.Min(1600, d.X));
            d.Y = Math.Max(0, Math.Min(720, d.Y));
            if (d.Couleur != null && !System.Text.RegularExpressions.Regex.IsMatch(d.Couleur, "^#[0-9A-Fa-f]{6}$")) d.Couleur = null;
            if (d.Etiquette != null && d.Etiquette.Length > 24) d.Etiquette = d.Etiquette.Substring(0, 24);
        }
        r.Album = r.Album ?? new List<string>();
        if (r.Theme != "Clair" && r.Theme != "Sombre") r.Theme = "Auto";
        r.Duree = Math.Max(3, Math.Min(60, r.Duree));
        return r;
    }

    public Reglages Copie() { var js = new JavaScriptSerializer(); return js.Deserialize<Reglages>(js.Serialize(this)); }
    // Écrit à côté puis échange : une coupure ne laisse jamais un fichier à moitié écrit.
    public void Ecrire()
    {
        string neuf = Fichier + ".tmp";
        File.WriteAllText(neuf, new JavaScriptSerializer().Serialize(this));
        if (File.Exists(Fichier)) File.Replace(neuf, Fichier, null); else File.Move(neuf, Fichier);
    }
}

public class Fond : INotifyPropertyChanged
{
    public string Nom { get; set; }
    public bool Supprimable { get { return Fichier != Reglages.Lively && Fichier != Reglages.ModeAlbum; } }
    static readonly string[] Images = { ".jpg", ".jpeg", ".png", ".bmp", ".webp" };
    public string Genre { get { return !Supprimable ? null : Images.Contains(Path.GetExtension(Fichier).ToLowerInvariant()) ? null : "Vidéo"; } }
    public string Glyphe { get { return Genre == null ? null : "\uE768"; } }
    public string NomSuppression { get { return "Supprimer " + Nom; } }
    public string Fichier; // vide = Lively
    ImageSource vignette;
    public ImageSource Vignette
    {
        get { return vignette; }
        set { vignette = value; if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Vignette")); }
    }
    public event PropertyChangedEventHandler PropertyChanged;
    public string Chemin { get { return Fichier == Reglages.Lively ? Wallpaper.Current() : Path.Combine(App.Fonds, Fichier); } }
}

// Boucle d'affichage : décode le fond, dessine la température, envoie à l'écran et à l'aperçu.
sealed class Moteur
{
    public const int W = 1600, H = 720;
    public const int ApW = 800, ApH = 360, HaloW = 20, HaloH = 9;
    public volatile Reglages R;
    public volatile bool Visible;
    public Action<string, bool> Etat;
    public Action<byte[], byte[]> Apercu; // fond seul : la fenêtre dessine les données par-dessus
    public Action<string> Mesures;
    volatile bool stop;
    Thread fil;

    public void Demarrer() { fil = new Thread(Boucle) { IsBackground = true }; fil.Start(); }
    public void Arreter() { stop = true; fil.Join(3000); }

    void Boucle()
    {
        Device dev = null;
        Sensors capteurs = null;
        Process ffmpeg = null;
        string source = null, dernierEtat = null;
        string mesures = "";
        Diaporama album = null;
        long essai = 0, seconde = 0, n = 0, relance = 0;
        var panneCapteurs = new Stopwatch();
        bool illisible = false, fixe = false; // fixe : l'image du fond est dans "brut", ffmpeg n'est plus nécessaire
        long apercu = 0;
        Reglages avant = null;
        var rendus = new List<Rendu>();
        var brut = new byte[W * H * 3];
        var horloge = Stopwatch.StartNew();
        Action<string, bool> dire = (s, ok) => { if (s != dernierEtat) { dernierEtat = s; Etat(s, ok); } };

        using (var image = new Gdi.Bitmap(W, H, PixelFormat.Format24bppRgb))
        using (var g = Gdi.Graphics.FromImage(image))
        using (var petit = new Gdi.Bitmap(ApW, ApH, PixelFormat.Format24bppRgb))
        using (var halo = new Gdi.Bitmap(HaloW, HaloH, PixelFormat.Format24bppRgb))
        {
            g.TextRenderingHint = Gdi.Text.TextRenderingHint.AntiAliasGridFit;
            while (!stop) try
            {
                long ms = horloge.ElapsedMilliseconds;
                var r = R;
                if (dev == null && ms >= essai)
                {
                    essai = ms + 2000;
                    try
                    {
                        dev = Device.Open();
                        byte[] modele = dev.Handshake();
                        if (!Device.Est1600x720(modele)) throw new Exception("ce modèle d'écran n'est pas encore pris en charge (code " + modele[24] + "-" + modele[36] + ")");
                        dev.Rotation = modele[36] == 3 ? 0 : 180; // monté tête en bas, sauf la variante 3
                        dire("Écran connecté", true);
                        avant = null; // première image à dessiner tout de suite
                    }
                    catch (Exception e)
                    {
                        if (dev != null) { dev.Dispose(); dev = null; }
                        dire(Process.GetProcessesByName("TRCC").Length > 0
                            ? "TRCC utilise l'écran. Quittez-le près de l'horloge."
                            : Majuscule(e.Message), false);
                    }
                }
                if (dev == null && !Visible) { Thread.Sleep(300); n = 0; horloge.Restart(); essai = seconde = relance = apercu = 0; avant = null; continue; }

                // Tout est redessiné si le fond bouge, si un réglage change, et une fois par seconde pour les mesures.
                bool top = ms >= seconde, redessiner = top || r != avant;
                avant = r;
                if (top)
                {
                    seconde = ms + 1000;
                    // Les capteurs ne sont lus que si une donnée affichée en a besoin.
                    bool utile = r.Donnees.Any(d => Mesure.Trouver(d.Id).DeCapteur);
                    if (utile && capteurs == null && (!panneCapteurs.IsRunning || panneCapteurs.ElapsedMilliseconds > 30000))
                        try { capteurs = new Sensors(); }
                        catch (Exception e) { App.Journal("Capteurs : " + e.Message); panneCapteurs.Restart(); } // les données affichent "--", nouvel essai plus tard
                    if (!utile && capteurs != null) { capteurs.Dispose(); capteurs = null; mesures = ""; }
                    if (capteurs != null) mesures = capteurs.Read();
                    if (Visible) Mesures(mesures);
                }
                if (redessiner) rendus = r.Donnees.Select(d => new Rendu(d, mesures)).ToList();
                if (r.Fond == Reglages.ModeAlbum)
                {
                    Tuer(ref ffmpeg);
                    source = null;
                    if (album == null) album = new Diaporama();
                    redessiner |= album.Bouge(r);
                    if (redessiner) album.Dessiner(g, W, H, r);
                }
                else
                {
                    if (album != null) { album.Dispose(); album = null; }
                    // Le chemin Lively est relu chaque seconde : le fond suit celui du bureau.
                    if (illisible && ms >= relance) { source = null; illisible = false; } // le fichier était peut-être en cours de copie
                    if (top || source == null)
                    {
                        string voulu = new Fond { Fichier = r.Fond }.Chemin ?? "";
                        // Windows réécrit son fond d'écran sous le même nom : la date compte aussi.
                        string cle = Dashboard.Fixe(voulu) && File.Exists(voulu) ? voulu + "|" + File.GetLastWriteTimeUtc(voulu).Ticks : voulu;
                        if (cle != source)
                        {
                            Tuer(ref ffmpeg);
                            source = cle;
                            fixe = false;
                            if (File.Exists(voulu)) ffmpeg = Dashboard.Frames(voulu, W, H);
                        }
                    }
                    if (fixe)
                    {
                        if (redessiner) Dashboard.CopyInto(image, brut);
                    }
                    else if (ffmpeg != null && Dashboard.ReadFully(ffmpeg.StandardOutput.BaseStream, brut))
                    {
                        redessiner = true;
                        Dashboard.CopyInto(image, brut);
                        if (dev != null) dire("Écran connecté", true);
                        fixe = Dashboard.Fixe(source.Split('|')[0]);
                        if (fixe) Tuer(ref ffmpeg);
                    }
                    else
                    {
                        if (redessiner || ffmpeg != null) { redessiner = true; g.Clear(Gdi.Color.Black); }
                        if (ffmpeg != null)
                        {
                            Tuer(ref ffmpeg);
                            illisible = true;
                            relance = ms + 5000;
                            App.Journal("Fond illisible : " + source);
                            if (dev != null) dire("Ce fond est illisible. Choisissez-en un autre.", false);
                        }
                    }
                }
                if (Visible && redessiner && (top || ms - apercu >= 90)) { apercu = ms; Apercu(Reduire(image, petit), Reduire(petit, halo)); }
                if (dev != null)
                {
                    if (redessiner) foreach (var d in rendus) d.Dessiner(g, d.Cadre(g));
                    try { if (redessiner) dev.SendJpeg(image, 80); else dev.Renvoyer(); }
                    catch (Exception e) { dev.Dispose(); dev = null; dire(Majuscule(e.Message), false); }
                }

                long attente = ++n * 1000 / Dashboard.Fps - horloge.ElapsedMilliseconds;
                if (attente > 0) Thread.Sleep((int)attente);
                else if (attente < -1000) { n = 0; horloge.Restart(); essai = seconde = relance = apercu = 0; } // après une veille, ne pas rattraper le retard d'un coup
            }
            catch (Exception e) // une panne imprévue ne ferme pas l'app : on la note et on repart
            {
                App.Journal(e.ToString());
                dire("Problème : " + e.Message, false);
                Thread.Sleep(1000);
            }
        }
        Tuer(ref ffmpeg);
        if (album != null) album.Dispose();
        if (capteurs != null) capteurs.Dispose();
        if (dev != null) dev.Dispose();
    }

    static string Majuscule(string s) { return char.ToUpper(s[0]) + s.Substring(1); }

    static void Tuer(ref Process p)
    {
        if (p == null) return;
        try { p.Kill(); } catch (Exception) { } // déjà terminé
        p.Dispose();
        p = null;
    }

    static byte[] Reduire(Gdi.Bitmap de, Gdi.Bitmap vers)
    {
        using (var g = Gdi.Graphics.FromImage(vers))
        {
            g.InterpolationMode = InterpolationMode.Bilinear; // 2 fois moins : moyenne exacte de 4 pixels, 3 fois plus rapide
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(de, 0, 0, vers.Width, vers.Height);
        }
        var d = vers.LockBits(new Gdi.Rectangle(0, 0, vers.Width, vers.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var b = new byte[d.Stride * vers.Height];
        Marshal.Copy(d.Scan0, b, 0, b.Length);
        vers.UnlockBits(d);
        return b;
    }
}

// Tâche planifiée : seul moyen de démarrer en administrateur sans question à chaque session.
static class Demarrage
{
    const string Nom = "WonderVision";

    static int Schtasks(string args)
    {
        using (var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true }))
        {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    public static bool Actif { get { return Schtasks("/query /tn " + Nom) == 0; } }

    public static bool Regler(bool oui)
    {
        if (!oui)
        {
            if (Schtasks("/delete /f /tn " + Nom) != 0) return false;
            Schtasks("/change /tn TRCCAppStartup /enable"); // échoue sans conséquence si TRCC est désinstallé
            return true;
        }
        string exe = System.Security.SecurityElement.Escape(Assembly.GetExecutingAssembly().Location);
        string qui = System.Security.SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
        string xml = Path.GetTempFileName();
        try
        {
            File.WriteAllText(xml, "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<Triggers><LogonTrigger><UserId>" + qui + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"A\"><UserId>" + qui + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
                + "<Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>"
                + "<Actions Context=\"A\"><Exec><Command>\"" + exe + "\"</Command><Arguments>-tray</Arguments></Exec></Actions></Task>", System.Text.Encoding.Unicode);
            if (Schtasks("/create /f /tn " + Nom + " /xml \"" + xml + "\"") != 0) return false;
        }
        finally { File.Delete(xml); }
        Schtasks("/change /tn TRCCAppStartup /disable");
        return true;
    }
}

public static class App
{
    public static readonly string Dossier = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Fonds = Path.Combine(Dossier, "fonds");
    static readonly string Vignettes = Path.Combine(Dossier, "vignettes");

    static Window fenetre;
    static Reglages reglages;
    static readonly Moteur moteur = new Moteur();
    static readonly ObservableCollection<Fond> liste = new ObservableCollection<Fond>();
    static bool quitter, apercuEnCours;

    // journal.txt, à côté de l'app : les pannes seulement, 100 Ko au plus.
    internal static void Journal(string texte)
    {
        try
        {
            string f = Path.Combine(Dossier, "journal.txt");
            if (File.Exists(f) && new FileInfo(f).Length > 100000) File.Delete(f);
            File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + texte + "\r\n");
        }
        catch (Exception) { } // le journal ne doit jamais causer une panne
    }

    static T Trouver<T>(string nom) where T : class { return (T)fenetre.FindName(nom); }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr h, int attribut, ref int valeur, int taille);

    [STAThread]
    public static void Main(string[] args)
    {
        // Une instance démarrée avant la dernière compilation est remplacée, sinon on ne ferait que réafficher l'ancienne version.
        var moi = Process.GetCurrentProcess();
        var compile = File.GetLastWriteTime(Assembly.GetExecutingAssembly().Location);
        foreach (var p in Process.GetProcessesByName(moi.ProcessName).Where(p => p.Id != moi.Id))
            try { if (p.StartTime < compile)
                {
                    // /t : avec ses outils vidéo et capteurs, qui sinon tourneraient seuls
                    using (Process.Start(new ProcessStartInfo("taskkill.exe", "/f /t /pid " + p.Id) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(5000);
                } }
            catch (Exception) { } // vient de se fermer
        bool premier;
        using (var ouvrir = new EventWaitHandle(false, EventResetMode.AutoReset, "WonderVision.Ouvrir", out premier))
        {
            if (!premier) { ouvrir.Set(); return; } // déjà lancée : on montre sa fenêtre
            Directory.CreateDirectory(Fonds);
            Directory.CreateDirectory(Vignettes);
            reglages = Reglages.Lire();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) => { Journal(e.Exception.ToString()); Annoncer("Problème : " + e.Exception.Message, false); e.Handled = true; };
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fenetre.xaml"))
                fenetre = (Window)XamlReader.Load(xaml);
            Preparer();
            ThreadPool.RegisterWaitForSingleObject(ouvrir, (s, e) => fenetre.Dispatcher.BeginInvoke((Action)Montrer), null, -1, false);

            using (var icone = Gdi.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
            using (var tray = new Forms.NotifyIcon { Icon = icone, Text = "Thermalright Wonder Vision", Visible = true })
            {
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Ouvrir", null, (s, e) => Montrer());
                menu.Items.Add("Quitter", null, (s, e) => { quitter = true; app.Shutdown(); });
                tray.ContextMenuStrip = menu;
                tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Montrer(); };
                tray.BalloonTipClicked += (s, e) => Montrer();
                SurveillerMaj(tray);
                if (!args.Contains("-tray")) Montrer();
                moteur.Demarrer();
                app.Run();
                tray.Visible = false;
            }
            moteur.Arreter();
        }
    }

    static MiseAJour maj; // trouvée, pas encore proposée

    static void SurveillerMaj(Forms.NotifyIcon tray)
    {
        Trouver<TextBlock>("Version").Text = "Version " + MiseAJour.Actuelle + ". Internet ne sert qu'à chercher les mises à jour.";
        if (!MiseAJour.Possible) return;
        try { File.Delete(MiseAJour.Setup); } catch (Exception) { } // reste de la dernière mise à jour
        fenetre.IsVisibleChanged += (s, e) => { if (fenetre.IsVisible) fenetre.Dispatcher.BeginInvoke((Action)ProposerMaj); };
        var minuteur = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        minuteur.Tick += async (s, e) =>
        {
            minuteur.Interval = TimeSpan.FromDays(1);
            try
            {
                var trouvee = await Task.Run(() => MiseAJour.Chercher());
                if (trouvee == null || trouvee.Version.ToString() == reglages.MajRefusee) return;
                maj = trouvee;
                if (fenetre.IsVisible) ProposerMaj();
                else tray.ShowBalloonTip(10000, "Mise à jour disponible", "Wonder Vision " + maj.Version + " est prête. Cliquez ici pour l'installer.", Forms.ToolTipIcon.Info);
            }
            catch (Exception) { } // hors ligne ou GitHub indisponible : nouvel essai demain
        };
        minuteur.Start();
    }

    static void ProposerMaj()
    {
        if (maj == null || Trouver<Grid>("Voile").Visibility == Visibility.Visible) return;
        var m = maj;
        maj = null;
        Confirmer("Installer la version " + m.Version + " ?", "Vous avez la version " + MiseAJour.Actuelle + ". L'app se relancera toute seule. Vos images et vos réglages sont conservés.", "Oui", async () =>
        {
            try
            {
                await Task.Run(() => m.Telecharger(p => fenetre.Dispatcher.BeginInvoke((Action)(() => Annoncer("Téléchargement de la mise à jour : " + p + " %", true)))));
                Process.Start(MiseAJour.Setup, "/maj");
                quitter = true;
                Application.Current.Shutdown();
            }
            catch (Exception e)
            {
                Journal("Mise à jour : " + e);
                Annoncer("La mise à jour n'a pas marché. Nouvel essai au prochain lancement.", false);
            }
        }, "Non", () => Changer(r => r.MajRefusee = m.Version.ToString()));
    }

    static void Montrer()
    {
        fenetre.Show();
        if (fenetre.WindowState == WindowState.Minimized) fenetre.WindowState = WindowState.Normal;
        fenetre.Activate();
    }

    static void Preparer()
    {
        fenetre.Icon = BitmapFrame.Create(Assembly.GetExecutingAssembly().GetManifestResourceStream("wonder.ico"));
        fenetre.SourceInitialized += (s, e) => Couleurs();
        Couleurs();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, e) => fenetre.Dispatcher.BeginInvoke((Action)Couleurs);
        fenetre.Closing += (s, e) => { if (!quitter) { e.Cancel = true; fenetre.Hide(); } }; // reste près de l'horloge
        EventHandler vue = (s, e) => moteur.Visible = fenetre.IsVisible && fenetre.WindowState != WindowState.Minimized;
        fenetre.StateChanged += vue;
        fenetre.IsVisibleChanged += (s, e) => vue(s, null);

        // Aperçu et halo
        var apercu = new WriteableBitmap(Moteur.ApW, Moteur.ApH, 96, 96, PixelFormats.Bgr24, null);
        var halo = new WriteableBitmap(Moteur.HaloW, Moteur.HaloH, 96, 96, PixelFormats.Bgr24, null);
        Trouver<ImageBrush>("Apercu").ImageSource = apercu;
        Trouver<Image>("Halo").Source = halo;
        moteur.Apercu = (a, h) =>
        {
            if (apercuEnCours) return;
            apercuEnCours = true;
            fenetre.Dispatcher.BeginInvoke((Action)(() =>
            {
                apercu.WritePixels(new Int32Rect(0, 0, Moteur.ApW, Moteur.ApH), a, a.Length / Moteur.ApH, 0);
                halo.WritePixels(new Int32Rect(0, 0, Moteur.HaloW, Moteur.HaloH), h, h.Length / Moteur.HaloH, 0);
                apercuEnCours = false;
            }));
        };
        moteur.Mesures = m => fenetre.Dispatcher.BeginInvoke((Action)(() => Scene.Actualiser(m)));
        moteur.Etat = (texte, ok) => fenetre.Dispatcher.BeginInvoke((Action)(() => { dernierTexte = texte; dernierOk = ok; Etat(texte, ok); }));

        // Fonds
        liste.Add(new Fond { Nom = "Fond Lively", Fichier = Reglages.Lively });
        liste.Add(new Fond { Nom = "Album photo", Fichier = Reglages.ModeAlbum });
        foreach (var f in Directory.GetFiles(Fonds).OrderBy(f => f))
            liste.Add(new Fond { Nom = Path.GetFileNameWithoutExtension(f), Fichier = Path.GetFileName(f) });
        var choix = Trouver<ListBox>("Fonds");
        choix.ItemsSource = liste;
        choix.SelectedItem = liste.FirstOrDefault(f => f.Fichier == reglages.Fond) ?? liste[0];
        var carteAlbum = Trouver<Border>("CarteAlbum");
        Action choisir = () =>
        {
            if (choix.SelectedItem == null) return;
            string f = ((Fond)choix.SelectedItem).Fichier;
            Changer(r => r.Fond = f);
            carteAlbum.Visibility = f == Reglages.ModeAlbum ? Visibility.Visible : Visibility.Collapsed;
        };
        choix.SelectionChanged += (s, e) => choisir();
        choisir();
        CreerVignettes(liste.Where(f => f.Fichier != Reglages.ModeAlbum).ToArray());
        PreparerAlbum();
        Scene.Preparer(fenetre, () => reglages, Changer);
        Trouver<Button>("Ajouter").Click += (s, e) => Ajouter(choix);
        // La croix de chaque vignette, ou Suppr : toujours avec confirmation.
        Action<Fond> demander = f =>
        {
            if (f != null && f.Supprimable)
                Confirmer("Supprimer le fond « " + f.Nom + " » ?", "Le fichier ira dans la Corbeille.", "Supprimer", () => Supprimer(choix, f));
        };
        choix.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, (RoutedEventHandler)((s, e) => demander(((FrameworkElement)e.OriginalSource).DataContext as Fond)));
        choix.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Delete) demander(choix.SelectedItem as Fond); };
        PreparerConfirmation();

        foreach (RadioButton b in Trouver<Panel>("Themes").Children)
        {
            string theme = (string)b.Tag;
            b.IsChecked = reglages.Theme == theme;
            b.Checked += (s, e) => { Changer(r => r.Theme = theme); Couleurs(); };
        }

        // Démarrage
        var demarrage = Trouver<CheckBox>("Demarrage");
        demarrage.IsChecked = Demarrage.Actif;
        Glisser(demarrage);
        RoutedEventHandler auto = (s, e) =>
        {
            bool oui = demarrage.IsChecked == true;
            if (oui == Demarrage.Actif || Demarrage.Regler(oui)) return;
            demarrage.IsChecked = !oui;
            Annoncer("Windows a refusé de changer le démarrage.", false);
        };
        demarrage.Checked += auto;
        demarrage.Unchecked += auto;
    }

    static string dernierTexte = "Recherche de l'écran…";
    static bool dernierOk;
    static readonly System.Windows.Threading.DispatcherTimer retour = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

    // Message de passage : l'état de l'écran revient ensuite.
    static void Annoncer(string texte, bool ok)
    {
        Etat(texte, ok);
        retour.Stop();
        retour.Tick -= Revenir;
        retour.Tick += Revenir;
        retour.Start();
    }

    static void Revenir(object s, EventArgs e) { retour.Stop(); Etat(dernierTexte, dernierOk); }

    static Action siOui, siNon;
    static IInputElement avantQuestion;

    static void Confirmer(string question, string detail, string bouton, Action oui, string autre = "Annuler", Action non = null)
    {
        siOui = oui;
        siNon = non;
        Trouver<Button>("Non").Content = autre;
        if (non == null) Trouver<Button>("Oui").ClearValue(Control.BackgroundProperty); // rouge : suppression
        else Trouver<Button>("Oui").Background = new SolidColorBrush(Color.FromRgb(0, 0x66, 0xCC));
        avantQuestion = System.Windows.Input.Keyboard.FocusedElement;
        Trouver<TextBlock>("Question").Text = question;
        Trouver<TextBlock>("QuestionDetail").Text = detail;
        Trouver<Button>("Oui").Content = bouton;
        Trouver<Grid>("Voile").Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation)
        {
            var temps = TimeSpan.FromMilliseconds(160);
            var douceur = new CubicEase { EasingMode = EasingMode.EaseOut };
            Trouver<Grid>("Voile").BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, temps));
            var zoom = Trouver<Border>("Boite").RenderTransform;
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, temps) { EasingFunction = douceur });
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, temps) { EasingFunction = douceur });
        }
        fenetre.UpdateLayout();
        Trouver<Button>("Non").Focus(); // Entrée annule : jamais de suppression par réflexe
    }

    static void PreparerConfirmation()
    {
        var voile = Trouver<Grid>("Voile");
        Action fermer = () => { voile.Visibility = Visibility.Collapsed; siOui = siNon = null; if (avantQuestion != null) avantQuestion.Focus(); };
        Action refuser = () => { var non = siNon; fermer(); if (non != null) non(); };
        Trouver<Button>("Non").Click += (s, e) => refuser();
        Trouver<Button>("Oui").Click += (s, e) => { var oui = siOui; fermer(); if (oui != null) oui(); };
        voile.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) { refuser(); e.Handled = true; } };
    }

    static void Etat(string texte, bool ok)
    {
        Trouver<TextBlock>("Etat").Text = texte;
        Trouver<Ellipse>("Voyant").Fill = new SolidColorBrush(ok ? Color.FromRgb(48, 178, 88) : Color.FromRgb(230, 120, 20));
    }

    // Copie avant modification : le moteur lit les réglages depuis un autre fil.
    static void Changer(Action<Reglages> modifier, bool ecrire = true)
    {
        reglages = reglages.Copie();
        modifier(reglages);
        moteur.R = reglages;
        if (!ecrire) return; // glissement en cours : on enregistre au relâchement
        try { reglages.Ecrire(); }
        catch (Exception e) { Annoncer("Réglages non enregistrés : " + e.Message, false); }
    }

    static void Glisser(CheckBox c)
    {
        Action<bool> aller = anime =>
        {
            c.ApplyTemplate();
            var pouce = (TranslateTransform)c.Template.FindName("Pouce", c);
            var duree = TimeSpan.FromMilliseconds(anime && SystemParameters.ClientAreaAnimation ? 180 : 0);
            pouce.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(c.IsChecked == true ? 18 : 0, duree) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        c.Loaded += (s, e) => aller(false);
        c.Checked += (s, e) => aller(true);
        c.Unchecked += (s, e) => aller(true);
    }

    static async void Ajouter(ListBox choix)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Ajouter un fond", Filter = "Vidéos et images|*.mp4;*.webm;*.mkv;*.mov;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (d.ShowDialog(fenetre) != true) return;
        string nom = Path.GetFileName(d.FileName), cible = Path.Combine(Fonds, nom);
        for (int i = 2; File.Exists(cible); i++) // ne jamais écraser un fond existant
            cible = Path.Combine(Fonds, nom = Path.GetFileNameWithoutExtension(d.FileName) + " " + i + Path.GetExtension(d.FileName));
        Annoncer("Import de « " + Path.GetFileName(d.FileName) + " »…", true);
        try { await Task.Run(() => File.Copy(d.FileName, cible)); }
        catch (Exception e) { Annoncer("Fond non ajouté : " + e.Message, false); return; }
        var fond = new Fond { Nom = Path.GetFileNameWithoutExtension(nom), Fichier = nom };
        liste.Add(fond);
        choix.SelectedItem = fond;
        CreerVignettes(fond);
    }

    // Vers la Corbeille : on peut revenir en arrière.
    static async void Supprimer(ListBox choix, Fond fond)
    {
        int i = liste.IndexOf(fond);
        if (choix.SelectedItem == fond) choix.SelectedItem = liste[i + 1 < liste.Count ? i + 1 : i - 1 > 1 ? i - 1 : 0]; // le voisin, sinon Lively
        liste.Remove(fond);
        string erreur = null;
        await Task.Run(() =>
        {
            for (int essai = 0; essai < 10; essai++) // le lecteur vidéo met jusqu'à une seconde à lâcher le fichier
                try
                {
                    using (File.Open(fond.Chemin, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } // encore lu ? on réessaie, sans la boîte de dialogue de Windows
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(fond.Chemin, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    erreur = null;
                    File.Delete(Path.Combine(Vignettes, fond.Fichier + ".jpg"));
                    return;
                }
                catch (Exception e)
                {
                    erreur = e.Message;
                    if (!File.Exists(fond.Chemin)) { erreur = null; return; }
                    Thread.Sleep(300);
                }
        });
        if (erreur == null) { Annoncer("« " + fond.Nom + " » est dans la Corbeille.", true); return; }
        liste.Insert(Math.Min(i, liste.Count), fond);
        Annoncer("Fond non supprimé : " + erreur, false);
    }

    static void PreparerAlbum()
    {
        var photos = new ObservableCollection<Fond>();
        var vues = Trouver<ListBox>("Photos");
        var vide = Trouver<TextBlock>("AlbumVide");
        vues.ItemsSource = photos;
        Action<string> montrer = chemin =>
        {
            var p = new Fond { Nom = Path.GetFileNameWithoutExtension(chemin), Fichier = chemin };
            photos.Add(p);
            Task.Run(() =>
            {
                try
                {
                    using (var b = Diaporama.Charger(chemin, 320, 144))
                    {
                        var v = Scene.EnImage(b);
                        fenetre.Dispatcher.BeginInvoke((Action)(() => { p.Vignette = v; if (photos.IndexOf(p) == 0) liste[1].Vignette = v; }));
                    }
                }
                catch (Exception) { fenetre.Dispatcher.BeginInvoke((Action)(() => Annoncer("Photo illisible : " + chemin, false))); }
            });
        };
        var deplier = Trouver<System.Windows.Controls.Primitives.ToggleButton>("Deplier");
        deplier.IsChecked = !reglages.AlbumReplie;
        RoutedEventHandler replier = (s, e) => Changer(r => r.AlbumReplie = deplier.IsChecked != true);
        deplier.Checked += replier;
        deplier.Unchecked += replier;
        Action etat = () =>
        {
            vide.Visibility = photos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            deplier.Content = photos.Count == 0 ? "Photos" : "Photos (" + photos.Count + ")"; // le nombre reste visible une fois replié
        };
        foreach (var c in reglages.Album) montrer(c);
        etat();

        Trouver<Button>("AjouterPhotos").Click += (s, e) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Choisir des photos", Multiselect = true, Filter = "Photos|*.jpg;*.jpeg;*.png;*.bmp" };
            if (d.ShowDialog(fenetre) != true) return;
            var neuves = d.FileNames.Except(reglages.Album).ToList();
            foreach (var c in neuves) montrer(c);
            Changer(r => r.Album.AddRange(neuves));
            deplier.IsChecked = true;
            etat();
        };
        Action<Fond> oter = p =>
        {
            photos.Remove(p); // la photo d'origine n'est pas touchée
            Changer(r => r.Album.Remove(p.Fichier));
            liste[1].Vignette = photos.Count > 0 ? photos[0].Vignette : null;
            etat();
        };
        Action<Fond> demander = p =>
        {
            if (p != null) Confirmer("Retirer « " + p.Nom + " » de l'album ?", "La photo reste sur votre PC.", "Retirer", () => oter(p));
        };
        vues.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, (RoutedEventHandler)((s, e) => demander(((FrameworkElement)e.OriginalSource).DataContext as Fond)));
        vues.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Delete) demander(vues.SelectedItem as Fond); };

        foreach (RadioButton b in Trouver<Panel>("Transitions").Children)
        {
            string style = (string)b.Tag;
            b.IsChecked = reglages.Transition == style;
            b.Checked += (s, e) => Changer(r => r.Transition = style);
        }
        var duree = Trouver<Slider>("Duree");
        var lu = Trouver<TextBlock>("DureeLue");
        duree.Value = reglages.Duree;
        lu.Text = reglages.Duree.ToString("0") + " s";
        duree.ValueChanged += (s, e) => { lu.Text = Math.Round(e.NewValue) + " s"; Changer(r => r.Duree = Math.Round(e.NewValue)); };
    }

    static void CreerVignettes(params Fond[] fonds)
    {
        Task.Run(() =>
        {
            foreach (var f in fonds) try // une image abîmée ne prive pas les autres de vignette
            {
                string source = f.Chemin, v = Path.Combine(Vignettes, (f.Fichier == "" ? "lively" : f.Fichier) + ".jpg");
                if (source == null) continue;
                if (f.Fichier == "" || !File.Exists(v)) // le fond Lively a pu changer
                    using (var p = Process.Start(new ProcessStartInfo(Dashboard.Ffmpeg, string.Format(
                        "-v error -y -i \"{0}\" -vf thumbnail=50,scale=320:144:force_original_aspect_ratio=increase,crop=320:144 -frames:v 1 \"{1}\"", source, v))
                    { UseShellExecute = false, CreateNoWindow = true }))
                        p.WaitForExit();
                if (!File.Exists(v)) continue;
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                b.UriSource = new Uri(v);
                b.EndInit();
                b.Freeze();
                var fond = f;
                fenetre.Dispatcher.BeginInvoke((Action)(() => fond.Vignette = b));
            }
            catch (Exception e) { Journal("Vignette de " + f.Nom + " : " + e.Message); }
        });
    }

    // Clair, sombre, ou comme Windows.
    static void Couleurs()
    {
        object clair = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        bool sombre = reglages.Theme == "Sombre" || reglages.Theme != "Clair" && clair is int && (int)clair == 0;
        Action<string, string, string> poser = (nom, c, s) =>
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(sombre ? s : c));
            b.Freeze();
            fenetre.Resources[nom] = b;
        };
        poser("Fond", "#F5F5F7", "#161618");
        poser("Carte", "#FFFFFF", "#242427");
        poser("Survol", "#E3E3E8", "#38383C");
        poser("Segment", "#FFFFFF", "#48484D");
        poser("Piste", "#8E8E93", "#6C6C72");
        poser("Texte", "#1D1D1F", "#F5F5F7");
        poser("Discret", "#6A6A6F", "#A1A1A6");
        poser("Danger", "#D70015", "#D70015");
        poser("Alerte", "#C80014", "#FF6961"); // texte rouge lisible sur Fond
        poser("Accent", "#0066CC", "#2997FF");

        IntPtr h = new WindowInteropHelper(fenetre).Handle;
        if (h == IntPtr.Zero) return;
        int mode = sombre ? 1 : 0, barre = sombre ? 0x181616 : 0xF7F5F5; // barre de titre fondue dans la fenêtre (BGR)
        DwmSetWindowAttribute(h, 20, ref mode, 4);
        DwmSetWindowAttribute(h, 35, ref barre, 4);
    }
}
