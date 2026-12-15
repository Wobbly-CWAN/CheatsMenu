using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>What the museum and fish map features share: reading an embedded table (tools/mapdata/gen.py writes them) and finding a sprite.</summary>
    internal static class MapTables
    {
        /// <summary>The rows of the embedded table whose resource name ends with <paramref name="file"/>. Null when it can't be read (why is in <paramref name="problem"/>).
        /// Lines starting with '#' are comments; the first other line must start with <paramref name="firstColumn"/>.</summary>
        internal static List<string[]> Read(string file, string firstColumn, int columns, out string problem)
        {
            problem = null;
            try
            {
                var asm = typeof(MapTables).Assembly;
                string res = null;
                foreach (var n in asm.GetManifestResourceNames()) if (n.EndsWith(file, StringComparison.Ordinal)) { res = n; break; }
                if (res == null) { problem = "this build of Cheats Menu has no " + file; return null; }
                var rows = new List<string[]>();
                using (var s = asm.GetManifestResourceStream(res))
                {
                    if (s == null) { problem = file + " can't be read"; return null; }
                    using (var r = new StreamReader(s, Encoding.UTF8))
                    {
                        bool header = false;
                        string line;
                        while ((line = r.ReadLine()) != null)
                        {
                            line = line.TrimEnd('\r');
                            if (line.Length == 0 || line[0] == '#') continue;
                            var cols = line.Split('\t');
                            if (!header)
                            {
                                header = true;
                                if (cols.Length != columns || cols[0] != firstColumn) { problem = file + " has an unexpected header"; return null; }
                                continue;
                            }
                            if (cols.Length != columns) { problem = file + ": a row has " + cols.Length + " columns, expected " + columns; return null; }
                            rows.Add(cols);
                        }
                    }
                }
                return rows;
            }
            catch (Exception e) { problem = file + " can't be read: " + e.Message; return null; }
        }

        internal static bool TryPoint(string x, string y, string z, out Vector3 p)
        {
            p = default;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            if (!float.TryParse(x, System.Globalization.NumberStyles.Float, c, out var fx)) return false;
            if (!float.TryParse(y, System.Globalization.NumberStyles.Float, c, out var fy)) return false;
            if (!float.TryParse(z, System.Globalization.NumberStyles.Float, c, out var fz)) return false;
            p = new Vector3(fx, fy, fz);
            return true;
        }

        /// <summary>The game's map sprite with exactly this name, from the toolkit's list of the map's icons. Null when the map has none (yet).</summary>
        internal static Sprite FindSprite(string spriteName)
        {
            if (!ModMap.EntriesAvailable) return null;
            foreach (var e in ModMap.Entries)
            {
                if (e == null || e.SpriteName != spriteName) continue;
                var s = e.Sprite;
                if (s) return s;
            }
            return null;
        }
    }
}
