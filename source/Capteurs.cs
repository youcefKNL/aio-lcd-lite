// Mesures du PC, lues par LibreHardwareMonitor (open source, dossier "capteurs").
// Le processeur et les ventilateurs demandent les droits administrateur et le pilote PawnIO.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;

sealed class Sensors : IDisposable
{
    readonly Computer pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsMotherboardEnabled = true, IsStorageEnabled = true };
    int tour;

    public Sensors() { pc.Open(); }

    // key : expression régulière sur le nom de la mesure. NaN si elle est absente.
    internal static float Value(string text, string type, string key)
    {
        var m = Regex.Match(text, "\"" + key + "\":\\{\"type\":\"" + type + "\",\"value\":\"(-?[0-9.]+)\"");
        return m.Success ? float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : float.NaN;
    }

    public string Read()
    {
        var texte = new StringBuilder();
        bool disques = tour++ % 30 == 0; // la température d'un disque bouge lentement et sa lecture coûte cher
        foreach (var h in pc.Hardware)
            try
            {
                if (h.HardwareType == HardwareType.Storage && !disques) continue;
                h.Update();
                foreach (var s in h.SubHardware) s.Update();
            }
            catch (Exception) { } // un composant muet ne prive pas des autres mesures

        var cpu = De(HardwareType.Cpu);
        // Sans pilote, la température et la puissance valent 0 : mieux vaut "--".
        Ajouter(texte, "CPU (Tctl/Tdie)", "temperature", Lire(cpu, SensorType.Temperature, @"Tctl|Tdie|^CPU Package$|^Core Max$"), true);
        Ajouter(texte, "Total CPU Usage", "usage", Lire(cpu, SensorType.Load, "^CPU Total$"), false);
        Ajouter(texte, "Core 0 Clock", "clock", Lire(cpu, SensorType.Clock, @"Core #1$"), true);
        Ajouter(texte, "CPU Package Power", "power", Lire(cpu, SensorType.Power, "Package"), true);

        // La carte dédiée, qui a le plus de mémoire, plutôt que la puce intégrée au processeur.
        var gpu = De(HardwareType.GpuNvidia, HardwareType.GpuAmd, HardwareType.GpuIntel)
            .OrderByDescending(h => Lire(new[] { h }, SensorType.SmallData, "^GPU Memory Total$") ?? 0).Take(1).ToList();
        Ajouter(texte, "GPU Temperature", "temperature", Lire(gpu, SensorType.Temperature, "^GPU Core$"), true);
        Ajouter(texte, "GPU Hot Spot Temperature", "temperature", Lire(gpu, SensorType.Temperature, "Hot Spot"), true);
        Ajouter(texte, "GPU Utilization", "usage", Lire(gpu, SensorType.Load, "^GPU Core$"), false);
        Ajouter(texte, "GPU Clock", "clock", Lire(gpu, SensorType.Clock, "^GPU Core$"), true);

        Ajouter(texte, "Physical Memory Load", "other", Lire(De(HardwareType.Memory).Where(h => !h.Name.Contains("Virtual")), SensorType.Load, "^Memory$"), true);
        Ajouter(texte, "Drive Temperature", "temperature", Lire(De(HardwareType.Storage), SensorType.Temperature, "."), true);
        var carte = De(HardwareType.Motherboard).SelectMany(h => h.SubHardware).ToList();
        Ajouter(texte, "AIO Pump", "fan", Lire(carte, SensorType.Fan, "Pump"), false);
        Ajouter(texte, "CPU", "fan", Lire(carte, SensorType.Fan, "^CPU(?!.*Pump)"), false);
        return texte.ToString();
    }

    IEnumerable<IHardware> De(params HardwareType[] types) { return pc.Hardware.Where(h => types.Contains(h.HardwareType)); }

    static float? Lire(IEnumerable<IHardware> de, SensorType type, string nom)
    {
        return de.SelectMany(h => h.Sensors).Where(s => s.SensorType == type && s.Value.HasValue && Regex.IsMatch(s.Name, nom)).Select(s => s.Value).FirstOrDefault();
    }

    static void Ajouter(StringBuilder texte, string nom, string type, float? v, bool positif)
    {
        if (v.HasValue && !float.IsNaN(v.Value) && (!positif || v > 0))
            texte.Append("\"" + nom + "\":{\"type\":\"" + type + "\",\"value\":\"" + v.Value.ToString("0.###", CultureInfo.InvariantCulture) + "\"},");
    }

    public void Dispose() { pc.Close(); }
}
