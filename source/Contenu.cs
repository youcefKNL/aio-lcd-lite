// Ce qui s'affiche sur l'écran : mesures à placer et album photo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;

// Une donnée posée sur l'écran. X et Y : son centre, en pixels de l'écran 1600x720.
public class Donnee
{
    public string Id;
    public double X = 800, Y = 360, Taille = 0.2;
    public string Etiquette;      // null = nom d'origine, "" = aucun
    public string Couleur;        // "#RRGGBB", null = automatique
    public string Police = "Gras";
}

// Une donnée prête à dessiner : le même rendu sert à l'écran et à l'aperçu.
struct Rendu
{
    string etiquette, texte, police;
    FontStyle style;
    Color couleur;
    float taille, x, y;
    Jauge jauge;

    public Rendu(Donnee d, string capteurs)
    {
        var m = Mesure.Trouver(d.Id);
        texte = m.Lire(capteurs, out couleur);
        if (d.Couleur != null) couleur = ColorTranslator.FromHtml(d.Couleur);
        etiquette = d.Etiquette ?? m.Etiquette;
        if (string.IsNullOrWhiteSpace(etiquette)) etiquette = null;
        police = d.Police == "Fin" ? "Segoe UI Light" : "Segoe UI";
        style = d.Police == "Fin" ? FontStyle.Regular : FontStyle.Bold;
        taille = (float)d.Taille; x = (float)d.X; y = (float)d.Y;
        jauge = d.Police == "Compteur" && m.DeCapteur ? new Jauge(m, m.Valeur(capteurs), texte, etiquette, d.Couleur) : null;
    }

    public string Texte { get { return texte; } }

    public RectangleF Cadre(Graphics g) { return jauge != null ? Jauge.Cadre(taille, x, y) : Dashboard.ValueBox(g, Moteur.W, Moteur.H, etiquette, texte, taille, x, y, police, style); }
    public void Dessiner(Graphics g, RectangleF cadre)
    {
        if (jauge != null) jauge.Dessiner(g, cadre);
        else Dashboard.DrawValue(g, Moteur.H, etiquette, texte, couleur, taille, cadre, police, style);
    }
}

// La jauge en arc du widget de l'écran Hyte Y70 : mêmes proportions (dessin de 190 x 190), couleurs et seuils.
sealed class Jauge
{
    const float L = 190, Rayon = 74, Debut = 135, Etendue = 270;
    static readonly Color Vert = ColorTranslator.FromHtml("#4FD18B"), Dore = ColorTranslator.FromHtml("#E8B04A"),
        Chaud = ColorTranslator.FromHtml("#FFB347"), Critique = ColorTranslator.FromHtml("#FF5A5A");
    readonly string nombre, unite, nom, max;
    readonly float part;
    readonly Color arc, chiffre;

    public Jauge(Mesure m, float valeur, string texte, string etiquette, string choix)
    {
        Couper(texte, out nombre, out unite);
        string ignore;
        Couper(m.Ecrire(m.Max), out max, out ignore);
        nom = etiquette;
        part = float.IsNaN(valeur) ? 0 : Math.Max(0, Math.Min(1, valeur / m.Max));
        arc = choix != null ? ColorTranslator.FromHtml(choix) : m.Alerte > 0 && valeur < 60 ? Vert : Dore;
        chiffre = m.Alerte > 0 && valeur >= m.Danger ? Critique : m.Alerte > 0 && valeur >= m.Alerte ? Chaud : Color.White;
    }

    // "58°" donne "58" et "°" ; "5,4 GHz" donne "5,4" et "GHz".
    static void Couper(string texte, out string nombre, out string unite)
    {
        int i = texte.TakeWhile(c => char.IsDigit(c) || c == ',' || c == '-').Count();
        nombre = texte.Substring(0, i);
        unite = texte.Substring(i).Trim();
    }

    public static RectangleF Cadre(float taille, float x, float y)
    {
        float w = taille * Moteur.H * 1.66f, h = w; // à la taille maximale, la jauge remplit la hauteur de l'écran
        return new RectangleF(Math.Max(0, Math.Min(Moteur.W - w, x - w / 2)), Math.Max(0, Math.Min(Moteur.H - h, y - h / 2)), w, h);
    }

    public void Dessiner(Graphics g, RectangleF cadre)
    {
        var avant = g.Save();
        g.TranslateTransform(cadre.X, cadre.Y);
        g.ScaleTransform(cadre.Width / L, cadre.Width / L);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using (var fond = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillEllipse(fond, 0, 0, L, L); // lisible sur une image claire
        using (var trait = Plume(Color.FromArgb(120, 255, 255, 255), 2))
            for (int i = 0; i <= 10; i++)
            {
                double a = (Debut + i * Etendue / 10) * Math.PI / 180;
                float c = (float)Math.Cos(a), s = (float)Math.Sin(a), bout = i % 5 == 0 ? 93 : 91;
                g.DrawLine(trait, 95 + 86 * c, 95 + 86 * s, 95 + bout * c, 95 + bout * s);
            }
        Arc(g, Color.FromArgb(50, 255, 255, 255), 11, Etendue);
        if (part > 0)
        {
            Arc(g, Color.FromArgb(60, arc), 17, Etendue * part); // halo
            Arc(g, arc, 11, Etendue * part);
        }
        bool dessous = unite.Length > 1; // "GHz" ou "tr/min" ne tient pas à côté du chiffre
        float largeur = Ecrire(g, nombre, 46, FontStyle.Bold, chiffre, 95, dessous ? 82 : 86, 112);
        if (unite != "") Ecrire(g, unite, 18, FontStyle.Regular, Color.FromArgb(200, 255, 255, 255), dessous ? 95 : 95 + largeur / 2 + 8, dessous ? 113 : 76, 70);
        if (nom != null) Ecrire(g, nom, 15, FontStyle.Bold, Color.FromArgb(225, 255, 255, 255), 95, 143, 66);
        Ecrire(g, "0", 11, FontStyle.Regular, Color.FromArgb(170, 255, 255, 255), 60, 164, 28);
        Ecrire(g, max, 11, FontStyle.Regular, Color.FromArgb(170, 255, 255, 255), 130, 164, 28);
        g.Restore(avant);
    }

    static Pen Plume(Color c, float epaisseur) { return new Pen(c, epaisseur) { StartCap = LineCap.Round, EndCap = LineCap.Round }; }

    static void Arc(Graphics g, Color c, float epaisseur, float angle)
    {
        using (var p = Plume(c, epaisseur)) g.DrawArc(p, 95 - Rayon, 95 - Rayon, 2 * Rayon, 2 * Rayon, Debut, angle);
    }

    // Texte centré, réduit s'il dépasse la place prévue. Renvoie sa largeur.
    static float Ecrire(Graphics g, string texte, float corps, FontStyle style, Color c, float x, float y, float place)
    {
        using (var f = (StringFormat)StringFormat.GenericTypographic.Clone())
        using (var essai = new Font("Segoe UI", corps, style, GraphicsUnit.Pixel))
        {
            f.Alignment = f.LineAlignment = StringAlignment.Center;
            f.FormatFlags |= StringFormatFlags.NoWrap;
            float w = g.MeasureString(texte, essai, PointF.Empty, f).Width, k = Math.Min(1, place / Math.Max(1, w));
            using (var police = new Font("Segoe UI", corps * k, style, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(c)) g.DrawString(texte, police, b, x, y, f);
            return w * k;
        }
    }
}

public sealed class Mesure
{
    public string Id, Nom, Etiquette, Groupe;
    string cle, type;
    Func<float, string> ecrire;
    Func<DateTime, string> heure;
    // Bout de la jauge, puis seuils orange et rouge (0 = aucun).
    // shortcut: maximums fixes, l'arc reste plein au-delà ; à rendre réglables si un composant les dépasse.
    public float Max, Alerte, Danger;

    static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    static Mesure Capteur(string groupe, string id, string nom, string etiquette, string type, string cle, Func<float, string> ecrire, float max = 100, float alerte = 0, float danger = 0)
    {
        return new Mesure { Groupe = groupe, Id = id, Nom = nom, Etiquette = etiquette, type = type, cle = cle, ecrire = ecrire, Max = max, Alerte = alerte, Danger = danger };
    }

    // cle : expression régulière sur le nom donné dans Capteurs.cs.
    public static readonly Mesure[] Toutes =
    {
        Capteur("cpu", "cpu-temp", "Processeur : température", "CPU", "temperature", @"CPU \(Tctl/Tdie\)", v => v.ToString("0") + "°", 100, 80, 90),
        Capteur("cpu", "cpu-usage", "Processeur : utilisation", "CPU", "usage", "Total CPU Usage", v => v.ToString("0") + " %"),
        Capteur("cpu", "cpu-freq", "Processeur : fréquence", "CPU", "clock", @"Core 0 Clock[^""]*", v => (v / 1000).ToString("0.0", Fr) + " GHz", 6000),
        Capteur("cpu", "cpu-watt", "Processeur : puissance", "CPU", "power", "CPU Package Power", v => v.ToString("0") + " W", 200),
        Capteur("gpu", "gpu-temp", "Carte graphique : température", "GPU", "temperature", "GPU Temperature", v => v.ToString("0") + "°", 100, 75, 85),
        Capteur("gpu", "gpu-chaud", "Carte graphique : point chaud", "GPU MAX", "temperature", "GPU Hot Spot Temperature", v => v.ToString("0") + "°", 110, 85, 95),
        Capteur("gpu", "gpu-usage", "Carte graphique : utilisation", "GPU", "usage", "GPU Utilization", v => v.ToString("0") + " %"),
        Capteur("gpu", "gpu-freq", "Carte graphique : fréquence", "GPU", "clock", "GPU Clock", v => v.ToString("0") + " MHz", 3500),
        Capteur("pc", "ram", "Mémoire : utilisation", "RAM", "other", "Physical Memory Load", v => v.ToString("0") + " %"),
        Capteur("pc", "ssd-temp", "SSD : température", "SSD", "temperature", "Drive Temperature", v => v.ToString("0") + "°", 100, 70, 80),
        Capteur("pc", "pompe", "Pompe de l'AIO : vitesse", "POMPE", "fan", "AIO Pump", v => v.ToString("0") + " tr/min", 4000),
        Capteur("pc", "ventilo", "Ventilateur du processeur : vitesse", "VENTILO", "fan", "CPU", v => v.ToString("0") + " tr/min", 2500),
        new Mesure { Groupe = "temps", Id = "heure", Nom = "Heure", heure = d => d.ToString("HH:mm") },
        new Mesure { Groupe = "temps", Id = "date", Nom = "Date", heure = d => d.ToString("ddd d MMMM", Fr) },
    };

    public bool DeCapteur { get { return heure == null; } }

    public static Mesure Trouver(string id) { return Toutes.FirstOrDefault(m => m.Id == id); }

    public string Ecrire(float v) { return float.IsNaN(v) ? "--" : ecrire(v); }
    public float Valeur(string capteurs) { return Sensors.Value(capteurs, type, cle); }

    public string Lire(string capteurs, out Color couleur)
    {
        couleur = Color.White;
        if (heure != null) return heure(DateTime.Now);
        float v = Valeur(capteurs);
        if (type == "temperature") couleur = Dashboard.TempColor(v);
        return Ecrire(v);
    }
}

sealed class Diaporama : IDisposable
{
    public static readonly string[] Styles = { "Fondu", "Noir", "Glissé", "Zoom", "Volet" };
    const int Passage = 1200; // durée d'une transition, en ms
    readonly Stopwatch horloge = Stopwatch.StartNew();
    readonly Random hasard = new Random();
    Bitmap avant, apres;
    string album, style;
    int index = -1;
    long debut, suivante;

    // Vrai tant qu'une transition est en cours ou sur le point de commencer.
    public bool Bouge(Reglages r)
    {
        return apres != null || r.Album.Count > 1 && horloge.ElapsedMilliseconds >= suivante;
    }

    public void Dessiner(Graphics g, int w, int h, Reglages r)
    {
        string cle = string.Join("|", r.Album);
        if (cle != album) { album = cle; index = -1; suivante = 0; }
        if (r.Album.Count == 0) { Vider(); g.Clear(Color.Black); return; }

        if (apres == null && horloge.ElapsedMilliseconds >= suivante && (index < 0 || r.Album.Count > 1))
        {
            for (int essai = 0; essai < r.Album.Count && apres == null; essai++) // une photo effacée ou abîmée est sautée
            {
                index = (index + 1) % r.Album.Count;
                try { apres = Charger(r.Album[index], w, h); } catch (Exception) { }
            }
            style = Styles.Contains(r.Transition) ? r.Transition : Styles[hasard.Next(Styles.Length)];
            debut = horloge.ElapsedMilliseconds;
            if (apres == null) suivante = debut + 2000;
        }

        if (apres == null) { Poser(g, avant, w, h); return; }
        float p = (horloge.ElapsedMilliseconds - debut) / (float)Passage;
        if (p >= 1)
        {
            if (avant != null) avant.Dispose();
            avant = apres; apres = null;
            suivante = horloge.ElapsedMilliseconds + (long)(r.Duree * 1000);
            Poser(g, avant, w, h);
            return;
        }
        Transition(g, avant, apres, style, p * p * (3 - 2 * p), w, h);
    }

    internal static void Transition(Graphics g, Bitmap a, Bitmap b, string style, float p, int w, int h)
    {
        switch (style)
        {
            case "Noir":
                g.Clear(Color.Black);
                if (p < 0.5f) Fondre(g, a, 1 - 2 * p, new RectangleF(0, 0, w, h));
                else Fondre(g, b, 2 * p - 1, new RectangleF(0, 0, w, h));
                break;
            case "Glissé":
                g.Clear(Color.Black);
                if (a != null) g.DrawImage(a, -p * w, 0, w, h);
                g.DrawImage(b, (1 - p) * w, 0, w, h);
                break;
            case "Zoom":
                Poser(g, a, w, h);
                float z = 1.15f - 0.15f * p;
                Fondre(g, b, p, new RectangleF(w * (1 - z) / 2, h * (1 - z) / 2, w * z, h * z));
                break;
            case "Volet":
                Poser(g, a, w, h);
                g.SetClip(new RectangleF(0, 0, w * p, h));
                g.DrawImage(b, 0, 0, w, h);
                g.ResetClip();
                break;
            default:
                Poser(g, a, w, h);
                Fondre(g, b, p, new RectangleF(0, 0, w, h));
                break;
        }
    }

    static void Poser(Graphics g, Bitmap b, int w, int h)
    {
        if (b == null) g.Clear(Color.Black); else g.DrawImage(b, 0, 0, w, h);
    }

    static void Fondre(Graphics g, Bitmap b, float opacite, RectangleF r)
    {
        if (b == null) return;
        using (var att = new ImageAttributes())
        {
            att.SetColorMatrix(new ColorMatrix { Matrix33 = opacite });
            g.DrawImage(b, new[] { r.Location, new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom) },
                new RectangleF(0, 0, b.Width, b.Height), GraphicsUnit.Pixel, att);
        }
    }

    // Une photo en largeur remplit l'écran ; une photo en hauteur reste entière, sur son propre fond flouté.
    internal static Bitmap Charger(string fichier, int w, int h)
    {
        using (var flux = File.OpenRead(fichier))
        using (var photo = new Bitmap(flux))
        {
            if (photo.PropertyIdList.Contains(274)) // orientation EXIF
            {
                int o = photo.GetPropertyItem(274).Value[0];
                if (o == 3) photo.RotateFlip(RotateFlipType.Rotate180FlipNone);
                if (o == 6) photo.RotateFlip(RotateFlipType.Rotate90FlipNone);
                if (o == 8) photo.RotateFlip(RotateFlipType.Rotate270FlipNone);
            }
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float remplir = Math.Max((float)w / photo.Width, (float)h / photo.Height);
                float entier = Math.Min((float)w / photo.Width, (float)h / photo.Height);
                if (photo.Height > photo.Width)
                {
                    using (var mini = new Bitmap(24, 11, PixelFormat.Format24bppRgb))
                    {
                        using (var m = Graphics.FromImage(mini)) Centrer(m, photo, remplir * 24 / w, 24, 11);
                        using (var bords = new ImageAttributes())
                        {
                            bords.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(mini, new Rectangle(0, 0, w, h), 0, 0, 24, 11, GraphicsUnit.Pixel, bords);
                        }
                    }
                    using (var voile = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillRectangle(voile, 0, 0, w, h);
                    Centrer(g, photo, entier, w, h);
                }
                else Centrer(g, photo, remplir, w, h);
            }
            return bmp;
        }
    }

    static void Centrer(Graphics g, Image i, float echelle, int w, int h)
    {
        float l = i.Width * echelle, t = i.Height * echelle;
        g.DrawImage(i, (w - l) / 2, (h - t) / 2, l, t);
    }

    void Vider()
    {
        if (avant != null) avant.Dispose();
        if (apres != null) apres.Dispose();
        avant = apres = null;
    }

    public void Dispose() { Vider(); }
}
