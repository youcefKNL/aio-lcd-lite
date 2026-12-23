// Les données posées sur l'aperçu : choix, retrait, glisser-déposer, flèches.
// Même dessin que sur l'écran (Dashboard.DrawValue), dans un repère de 1600x720.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Gdi = System.Drawing;

static class Scene
{
    const int Marge = 8; // place pour l'ombre du texte et le cadre de sélection
    static Window fenetre;
    static Canvas toile;
    static ListBox noms;
    static Slider taille;
    static TextBlock position;
    static TextBox etiquette;
    static Panel couleurs, polices, choix;
    static Popup menu;
    static DateTime ferme;
    static Func<Reglages> lire;
    static Action<Action<Reglages>, bool> changer;
    static string mesures = "", choisie;
    static bool synchro; // vrai pendant que le code, et non l'utilisateur, change les contrôles
    static readonly Dictionary<string, Border> vues = new Dictionary<string, Border>();
    static readonly Dictionary<string, TextBlock> valeurs = new Dictionary<string, TextBlock>(); // valeur du moment, dans la liste
    static readonly Dictionary<string, Gdi.RectangleF> cadres = new Dictionary<string, Gdi.RectangleF>();

    public static void Preparer(Window f, Func<Reglages> reglages, Action<Action<Reglages>, bool> modifier)
    {
        fenetre = f;
        lire = reglages;
        changer = modifier;
        toile = (Canvas)f.FindName("Scene");
        noms = (ListBox)f.FindName("Donnees");
        taille = (Slider)f.FindName("Taille");
        position = (TextBlock)f.FindName("Position");
        noms.SelectionChanged += (s, e) => { if (!synchro && noms.SelectedItem != null) Choisir((string)((ListBoxItem)noms.SelectedItem).Tag); };
        noms.KeyDown += (s, e) => { if (e.Key == Key.Delete) Retirer(); };
        etiquette = (TextBox)f.FindName("Etiquette");
        couleurs = (Panel)f.FindName("CouleursDonnee");
        polices = (Panel)f.FindName("Polices");
        etiquette.TextChanged += (s, e) =>
        {
            if (synchro || choisie == null) return;
            string t = etiquette.Text.Trim();
            Modifier(d => d.Etiquette = t == (Mesure.Trouver(d.Id).Etiquette ?? "") ? null : t);
        };
        couleurs.AddHandler(ToggleButton.CheckedEvent, (RoutedEventHandler)((s, e) =>
        {
            string c = (string)((FrameworkElement)e.OriginalSource).Tag;
            if (!synchro && choisie != null) Modifier(d => d.Couleur = c == "" ? null : c);
        }));
        polices.AddHandler(ToggleButton.CheckedEvent, (RoutedEventHandler)((s, e) =>
        {
            string p = (string)((FrameworkElement)e.OriginalSource).Tag;
            if (!synchro && choisie != null) Modifier(d => d.Police = p);
        }));
        taille.ValueChanged += (s, e) =>
        {
            if (!synchro && choisie != null) Modifier(d => d.Taille = Math.Round(e.NewValue, 3));
        };
        ((Button)f.FindName("RetirerDonnee")).Click += (s, e) => Retirer();
        var ajouter = (Button)f.FindName("AjouterDonnee");
        menu = (Popup)f.FindName("Menu");
        choix = (Panel)f.FindName("Mesures");
        menu.Closed += (s, e) => ferme = DateTime.UtcNow;
        menu.KeyDown += (s, e) => { if (e.Key == Key.Escape) { menu.IsOpen = false; ajouter.Focus(); } };
        ajouter.Click += (s, e) =>
        {
            if ((DateTime.UtcNow - ferme).TotalMilliseconds < 250) return; // ce même clic vient de fermer le menu
            Remplir();
            menu.IsOpen = true;
            choix.Children.OfType<Button>().First().Focus();
        };
        Reconstruire(lire().Donnees.Select(d => d.Id).FirstOrDefault());
    }

    // Une ligne par donnée, cochée si elle est à l'écran ; le menu reste ouvert pour en choisir plusieurs.
    static void Remplir()
    {
        choix.Children.Clear();
        string groupe = null;
        foreach (var m in Mesure.Toutes)
        {
            if (groupe != null && groupe != m.Groupe)
            {
                var trait = new Border { Height = 1, Margin = new Thickness(10, 5, 10, 5) };
                trait.SetResourceReference(Border.BackgroundProperty, "Survol");
                choix.Children.Add(trait);
            }
            groupe = m.Groupe;
            string id = m.Id, nom = m.Nom;
            var coche = new TextBlock { Text = "✓", FontWeight = FontWeights.Bold };
            coche.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            DockPanel.SetDock(coche, Dock.Right);
            var contenu = new DockPanel();
            contenu.Children.Add(coche);
            contenu.Children.Add(new TextBlock { Text = nom });
            var ligne = new Button { Content = contenu, Style = (Style)fenetre.FindResource("Choix") };
            Action marquer = () =>
            {
                bool oui = lire().Donnees.Any(d => d.Id == id);
                coche.Visibility = oui ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetName(ligne, nom + (oui ? ", affichée" : ", non affichée"));
            };
            marquer();
            ligne.Click += (s, e) =>
            {
                if (lire().Donnees.Any(d => d.Id == id)) { Choisir(id); Retirer(); }
                else Ajouter(id);
                marquer();
            };
            choix.Children.Add(ligne);
        }
    }

    static void Modifier(Action<Donnee> action)
    {
        changer(r => action(Trouver(r)), true);
        Dessiner(Trouver(lire()));
    }

    static Donnee Trouver(Reglages r) { return r.Donnees.First(d => d.Id == choisie); }

    internal static void Ajouter(string id)
    {
        changer(r => r.Donnees.Add(new Donnee { Id = id }), true);
        Reconstruire(id);
    }

    internal static void Retirer()
    {
        if (choisie == null) return;
        changer(r => r.Donnees.RemoveAll(d => d.Id == choisie), true);
        Reconstruire(lire().Donnees.Select(d => d.Id).LastOrDefault());
    }

    static void Reconstruire(string selection)
    {
        toile.Children.Clear();
        vues.Clear();
        valeurs.Clear();
        synchro = true;
        noms.Items.Clear();
        foreach (var d in lire().Donnees)
        {
            string id = d.Id, nom = Mesure.Trouver(id).Nom;
            var vue = new Border
            {
                Child = Contenu(id), Background = Brushes.Transparent, CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(4), Focusable = true, Cursor = Cursors.SizeAll, FocusVisualStyle = null
            };
            AutomationProperties.SetName(vue, nom);
            Brancher(vue, id);
            vues[id] = vue;
            toile.Children.Add(vue);
            var valeur = new TextBlock { Margin = new Thickness(8, 0, 0, 0) };
            valeur.SetResourceReference(TextBlock.ForegroundProperty, "Discret");
            DockPanel.SetDock(valeur, Dock.Right);
            valeurs[id] = valeur;
            var contenu = new DockPanel();
            contenu.Children.Add(valeur);
            contenu.Children.Add(new TextBlock { Text = nom, TextTrimming = TextTrimming.CharacterEllipsis });
            var ligne = new ListBoxItem { Content = contenu, Tag = id, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(ligne, nom);
            noms.Items.Add(ligne);
            Dessiner(d);
        }
        synchro = false;
        Choisir(selection);
    }

    // Le texte, et le rond bleu à tirer pour changer la taille.
    static Grid Contenu(string id)
    {
        var rond = new Ellipse
        {
            Width = 40, Height = 40, Stroke = Brushes.White, StrokeThickness = 5, Cursor = Cursors.SizeNWSE,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
        };
        rond.SetResourceReference(Shape.FillProperty, "Accent");
        double distance = 1, depart = 0;
        Point centre = new Point();
        rond.MouseLeftButtonDown += (s, e) =>
        {
            centre = Centre(id);
            depart = Trouver(lire()).Taille;
            distance = Math.Max(1, (e.GetPosition(toile) - centre).Length);
            rond.CaptureMouse();
            e.Handled = true;
        };
        rond.MouseMove += (s, e) =>
        {
            if (!rond.IsMouseCaptured) return;
            Tailler(id, depart * (e.GetPosition(toile) - centre).Length / distance);
            e.Handled = true;
        };
        rond.MouseLeftButtonUp += (s, e) => { if (rond.IsMouseCaptured) { rond.ReleaseMouseCapture(); e.Handled = true; } };
        rond.LostMouseCapture += (s, e) => { changer(r => { }, true); e.Handled = true; };
        var g = new Grid();
        g.Children.Add(new Image { Stretch = Stretch.None });
        g.Children.Add(rond);
        return g;
    }

    internal static void Tailler(string id, double valeur)
    {
        valeur = Math.Round(Math.Max(0.05, Math.Min(0.6, valeur)), 3);
        changer(r => r.Donnees.First(d => d.Id == id).Taille = valeur, false);
        Dessiner(lire().Donnees.First(d => d.Id == id));
        synchro = true;
        taille.Value = valeur;
        synchro = false;
    }

    static void Choisir(string id)
    {
        choisie = id;
        foreach (var v in vues)
        {
            ((Grid)v.Value.Child).Children[1].Visibility = v.Key == id ? Visibility.Visible : Visibility.Collapsed;
            if (v.Key == id) v.Value.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else v.Value.BorderBrush = Brushes.Transparent;
        }
        synchro = true;
        noms.SelectedItem = noms.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == id);
        if (id != null)
        {
            var d = Trouver(lire());
            taille.Value = d.Taille;
            etiquette.Text = d.Etiquette ?? Mesure.Trouver(id).Etiquette ?? "";
            foreach (RadioButton b in couleurs.Children) b.IsChecked = (string)b.Tag == (d.Couleur ?? "");
            bool jauge = Mesure.Trouver(id).DeCapteur; // l'heure et la date n'ont pas de maximum : pas de compteur
            foreach (RadioButton b in polices.Children)
            {
                b.IsChecked = (string)b.Tag == (!jauge && d.Police == "Compteur" ? "Gras" : d.Police);
                if ((string)b.Tag == "Compteur") b.Visibility = jauge ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        synchro = false;

        ((UIElement)fenetre.FindName("Detail")).Visibility = id == null ? Visibility.Collapsed : Visibility.Visible;
        ((UIElement)fenetre.FindName("Aide")).Visibility = id == null ? Visibility.Hidden : Visibility.Visible; // garde sa place : rien ne saute
        ((UIElement)fenetre.FindName("AucuneDonnee")).Visibility = id == null ? Visibility.Visible : Visibility.Collapsed;
        Situer();
    }

    static void Brancher(Border vue, string id)
    {
        Point prise = new Point(); // écart entre le curseur et le centre, gardé pendant tout le geste
        bool bouge = false;
        vue.MouseLeftButtonDown += (s, e) =>
        {
            Choisir(id);
            vue.Focus();
            var p = e.GetPosition(toile);
            prise = new Point(p.X - Centre(id).X, p.Y - Centre(id).Y);
            bouge = false;
            vue.CaptureMouse();
            e.Handled = true;
        };
        vue.MouseMove += (s, e) =>
        {
            if (!vue.IsMouseCaptured) return;
            var p = e.GetPosition(toile);
            bouge |= Placer(id, p.X - prise.X, p.Y - prise.Y, false);
        };
        vue.LostMouseCapture += (s, e) => { if (bouge) changer(r => { }, true); };
        vue.MouseLeftButtonUp += (s, e) => vue.ReleaseMouseCapture();
        vue.GotKeyboardFocus += (s, e) => { if (choisie != id) Choisir(id); };
        vue.KeyDown += (s, e) =>
        {
            int pas = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
            int dx = e.Key == Key.Left ? -pas : e.Key == Key.Right ? pas : 0, dy = e.Key == Key.Up ? -pas : e.Key == Key.Down ? pas : 0;
            if (dx != 0 || dy != 0) Placer(id, Centre(id).X + dx, Centre(id).Y + dy, true);
            else if (e.Key == Key.Delete) Retirer();
            else return;
            e.Handled = true;
        };
    }

    static Point Centre(string id)
    {
        var c = cadres[id];
        return new Point(c.X + c.Width / 2, c.Y + c.Height / 2);
    }

    // Déplace le centre au pixel voulu, sans sortir de l'écran. Renvoie vrai si la donnée a bougé.
    internal static bool Placer(string id, double x, double y, bool ecrire)
    {
        var c = cadres[id];
        x = Math.Round(Math.Max(c.Width / 2, Math.Min(Moteur.W - c.Width / 2, x)));
        y = Math.Round(Math.Max(c.Height / 2, Math.Min(Moteur.H - c.Height / 2, y)));
        var d = lire().Donnees.First(i => i.Id == id);
        if (d.X == x && d.Y == y) return false;
        changer(r => { var n = r.Donnees.First(i => i.Id == id); n.X = x; n.Y = y; }, ecrire);
        Dessiner(lire().Donnees.First(i => i.Id == id));
        return true;
    }

    public static void Actualiser(string texte)
    {
        mesures = texte;
        foreach (var d in lire().Donnees) Dessiner(d);
    }

    static void Dessiner(Donnee d)
    {
        var rendu = new Rendu(d, mesures);
        Gdi.RectangleF c;
        using (var un = new Gdi.Bitmap(1, 1))
        using (var g = Gdi.Graphics.FromImage(un))
            c = rendu.Cadre(g);
        using (var b = new Gdi.Bitmap((int)Math.Ceiling(c.Width) + 2 * Marge, (int)Math.Ceiling(c.Height) + 2 * Marge, Gdi.Imaging.PixelFormat.Format32bppPArgb))
        {
            using (var g = Gdi.Graphics.FromImage(b))
            {
                g.TextRenderingHint = Gdi.Text.TextRenderingHint.AntiAliasGridFit;
                rendu.Dessiner(g, new Gdi.RectangleF(Marge, Marge, c.Width, c.Height));
            }
            ((Image)((Grid)vues[d.Id].Child).Children[0]).Source = EnImage(b);
        }
        cadres[d.Id] = c;
        valeurs[d.Id].Text = rendu.Texte;
        Canvas.SetLeft(vues[d.Id], c.X - Marge - 4);
        Canvas.SetTop(vues[d.Id], c.Y - Marge - 4);
        Situer();
    }

    static void Situer()
    {
        if (choisie == null || !cadres.ContainsKey(choisie)) return;
        var p = Centre(choisie);
        position.Text = string.Format("X {0:0}   Y {1:0}", p.X, p.Y);
    }

    internal static BitmapSource EnImage(Gdi.Bitmap b)
    {
        var d = b.LockBits(new Gdi.Rectangle(0, 0, b.Width, b.Height), Gdi.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
        var s = BitmapSource.Create(b.Width, b.Height, 96, 96, b.PixelFormat == Gdi.Imaging.PixelFormat.Format24bppRgb ? PixelFormats.Bgr24 : PixelFormats.Pbgra32,
            null, d.Scan0, d.Stride * b.Height, d.Stride);
        b.UnlockBits(d);
        s.Freeze();
        return s;
    }
}
