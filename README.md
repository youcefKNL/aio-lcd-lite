# Wonder Vision

**Une app légère pour l'écran LCD du Thermalright Wonder Vision 360, à la place de TRCC.**
*A lightweight Windows app for the Thermalright Wonder Vision 360 LCD, replacing TRCC. The interface is in French for now.*

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="captures/illustration-noir.png">
  <img alt="Illustration du Wonder Vision 360 avec l'app à l'écran" src="captures/illustration-blanc.png">
</picture>

<sub>Illustration. Photos du produit : [test de Tom's Hardware](https://www.tomshardware.com/pc-components/liquid-cooling/thermalright-wonder-vision-360-ub-argb-black-review).</sub>

Vos images, vos vidéos, vos photos et vos températures, placées à la souris, exactement là où vous les voulez. Sans compte, et **sans TRCC**.

### [⬇️ Télécharger Wonder Vision pour Windows](../../releases/latest/download/WonderVision-Setup.exe)

Windows 10 ou 11 (64 bits). Un seul fichier : double-cliquez, c'est installé.

> [!IMPORTANT]
> **Fermez ou désinstallez TRCC avant d'essayer.** Les deux apps ne peuvent pas utiliser l'écran en même temps.

> Projet personnel et indépendant, **non affilié à Thermalright**. « Thermalright » et « Wonder Vision » appartiennent à leur propriétaire.

![L'app en mode sombre](captures/sombre.png)

## Ce que vous pouvez faire

- **Placer chaque donnée à la souris** sur un aperçu en direct de l'écran, et changer sa taille, sa couleur, son nom et son style.
- **Afficher des compteurs** en arc, qui passent au jaune puis au rouge quand ça chauffe.
- **Choisir vos données** : processeur, carte graphique, ventilateur, heure, date…
- **Mettre une image ou une vidéo** en fond, ou reprendre votre fond animé [Lively Wallpaper](https://www.rocksdanister.com/lively/).
- **Lancer un album photo** avec 5 transitions (fondu, au noir, glissé, zoom, volet), choisies ou au hasard.
- **Passer en clair, en sombre ou en automatique**, comme Windows.
- **Démarrer avec Windows**, directement près de l'horloge.
- **Se mettre à jour en un clic** : l'app vous prévient quand une nouvelle version sort, vous répondez oui ou non.

| Mode clair | Album photo |
|---|---|
| ![Mode clair](captures/clair.png) | ![Album photo](captures/album.png) |

L'image envoyée à l'écran :

![Image envoyée à l'écran](captures/ecran.jpg)

<sub>Captures faites avec des valeurs de démonstration.</sub>

## Légère et fluide

L'écran reçoit toujours **20 images par seconde**, mais l'app ne recalcule l'image que si elle change.

| Part d'un cœur de processeur | Avant optimisation | Maintenant | Gain |
|---|---:|---:|---:|
| Album photo, entre deux transitions | 13,5 % | **1,6 %** | −88 % |
| Image fixe | 16,9 % | **4,4 %** | −74 % |
| Vidéo | 16,1 % | **11,2 %** | −30 % |
| Vidéo, fenêtre de l'app ouverte | 26,6 % | **18,2 %** | −32 % |

- **Mémoire** : environ 70 à 90 Mo fenêtre fermée, 210 à 235 Mo ouverte.
- **Rien d'inutile** : les capteurs ne se lancent que si une donnée affichée en a besoin, et le lecteur vidéo s'arrête sur une image fixe.

<sub>« Avant » est la version précédente de cette app, pas TRCC. Mesuré sur un PC à 16 cœurs logiques avec un écran simulé. Le lecteur vidéo ajoute environ 7 % d'un cœur quand il tourne. Les capteurs ne sont pas comptés.</sub>

## Est-ce que ça marche avec mon écran ?

| Écran | État |
|---|---|
| Wonder Vision 360 (code `64-1`) | ✅ Testé |
| Autres écrans `87AD:70DB` reconnus en 1600 × 720 | 🟡 Devraient marcher, à confirmer |
| Autres résolutions (480 × 480, 640 × 480, 320 × 240…) | ❌ Pas pris en charge |

Plusieurs modèles Thermalright partagent le même identifiant USB. L'app demande donc son modèle à l'écran, et n'envoie rien s'il n'est pas compatible : elle affiche alors un code. [Ouvrez un ticket](../../issues) avec ce code et le nom de votre modèle.

**Capteurs** : l'app a été essayée sur un seul PC, avec un processeur AMD Ryzen et une carte graphique AMD Radeon. Intel et NVIDIA sont prévus, mais pas encore testés. Une donnée introuvable affiche « -- ».

## Installer

1. **Fermez TRCC** : clic droit sur son icône près de l'horloge, puis quitter. Vous pouvez aussi le désinstaller.
2. **[Téléchargez WonderVision-Setup.exe](../../releases/latest/download/WonderVision-Setup.exe)** et double-cliquez dessus.
3. Cliquez sur **Installer**. L'icône **Wonder Vision** apparaît sur votre bureau.

Tout est inclus, il n'y a rien d'autre à télécharger.

**Windows affiche « Windows a protégé votre ordinateur » ?** C'est normal pour une app gratuite non signée. Cliquez sur *Informations complémentaires*, puis *Exécuter quand même*.

**Pourquoi les droits administrateur ?** Windows les exige pour lire la température du processeur. L'installateur ajoute aussi [PawnIO](https://pawnio.eu/), le pilote open source qui sert à la lire.

**Désinstaller** : Paramètres Windows > Applications > Wonder Vision. Vous pouvez garder vos images et vos réglages. PawnIO se retire séparément, car d'autres apps peuvent s'en servir.

<details>
<summary>Pour les curieux : le code et le protocole de l'écran</summary>

Tout le code est dans le dossier [`source`](source).

L'écran utilise WinUSB, interface `{1D4B2365-4749-48EA-B38A-7C6FDDDD7E26}`, sortie `0x01`, entrée `0x81`.

**Initialisation** : écrire 64 octets (`12 34 56 78`, des zéros, `01` à l'octet 56), puis lire 1024 octets. L'octet 24 donne le modèle, l'octet 36 la variante.

**Image** : un en-tête de 64 octets, suivi d'un JPEG.

| Octet | Valeur |
|---|---|
| 0 | `12 34 56 78` |
| 4 | `02` |
| 8 | largeur (u32 LE) |
| 12 | hauteur (u32 LE) |
| 56 | `02` |
| 60 | taille du JPEG (u32 LE) |

Si la taille totale est un multiple de 512, envoyer ensuite un paquet vide.
</details>

## Vie privée

Vos images et vos réglages restent sur votre PC. L'app va sur internet seulement pour demander à GitHub, une fois par jour, s'il existe une nouvelle version.

## Merci

L'app est livrée avec ces logiciels libres, dont les licences sont dans le dossier d'installation :

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL 2.0) et [PawnIO](https://github.com/namazso/PawnIO) (GPL 2) pour les capteurs ;
- [ffmpeg](https://ffmpeg.org) (GPL 3) pour les vidéos.

Les codes de modèles viennent de la documentation de [thermalright-trcc-linux](https://github.com/Lexonight1/thermalright-trcc-linux), à essayer si vous êtes sous Linux.
