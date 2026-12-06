using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace ConsoleOverlay
{
    // Una fila configurable de la pantalla principal del menú.
    internal sealed class MenuRowDef
    {
        public string Id;
        public string Name;      // texto en español (clave de traducción)
        public int Group;        // 0 = juego, 1 = información, 2 = sistema
        public bool CanHide;
        public bool InMinimal;   // visible en el perfil «Mínimo»

        public MenuRowDef(string id, string name, int group, bool canHide, bool inMinimal)
        {
            Id = id;
            Name = name;
            Group = group;
            CanHide = canHide;
            InMinimal = inMinimal;
        }
    }

    // Aspecto del menú (se rellena desde los ajustes y lo lee la ventana).
    internal static class MenuLook
    {
        // Filas de la pantalla principal, en el orden por defecto. El orden y la visibilidad se guardan como lista de identificadores:
        // si una versión futura añade una fila, aparece al final sin deshacer lo elegido.
        internal static readonly MenuRowDef[] Rows =
        {
            new MenuRowDef("back", "Volver al juego", 0, false, true),
            new MenuRowDef("screenshot", "Capturar pantalla", 0, true, true),
            new MenuRowDef("clip", "Guardar clip", 0, true, false),
            new MenuRowDef("record", "Grabar vídeo", 0, true, false),
            new MenuRowDef("captures", "Capturas y clips", 0, true, false),
            new MenuRowDef("achievements", "Logros", 0, true, true),
            new MenuRowDef("downloads", "Descargas", 1, true, false),
            new MenuRowDef("music", "Música", 1, true, false),
            new MenuRowDef("browse", "Ir a Playnite", 2, true, true),
            new MenuRowDef("removeadmin", "Quitar modo administrador del juego", 2, true, false),
            new MenuRowDef("end", "Finalizar juego", 2, true, true),
            new MenuRowDef("power", "Energía", 2, false, true)
        };

        internal static MenuRowDef Def(string id)
        {
            return Rows.FirstOrDefault(r => r.Id == id);
        }

        // Valores actuales.
        internal static bool Minimal = true;          // estilo de fila: true = solo la fila enfocada lleva pastilla
        internal static string Accent = "rows";       // «rows» = un color por fila; si no, un único color de acento
        internal static double TextScale = 1.0;
        internal static double ListWidth = 540;
        internal static bool ShowDesc = true;
        internal static bool Separators = true;
        internal static bool Reduced;                 // movimiento reducido: sin deslizamientos, zoom ni paralaje

        internal static void Apply(ConsoleOverlaySettings s)
        {
            Minimal = s.MenuRowStyle != "cards";
            Accent = string.IsNullOrEmpty(s.MenuRowAccent) ? "rows" : s.MenuRowAccent;
            TextScale = s.MenuTextSize == "xlarge" ? 1.3 : (s.MenuTextSize == "large" ? 1.15 : 1.0);
            ListWidth = s.MenuListWidth == "wide" ? 880 : (s.MenuListWidth == "normal" ? 800 : 734);
            ShowDesc = s.MenuShowDesc;
            Separators = s.MenuSeparators;
            Reduced = s.MenuReducedMotion;
        }

        // «Blanco (clásico)»: la fila enfocada es una tarjeta blanca con el texto oscuro, como en las versiones anteriores a la
        // 1.3.0; los iconos conservan el color propio de cada acción.
        internal static bool WhiteSelect
        {
            get { return Accent == "classic"; }
        }

        // Color único de acento (null = un color por fila).
        internal static Color? SingleAccent()
        {
            switch (Accent)
            {
                case "blue": return Color.FromRgb(0x3F, 0x8C, 0xFF);
                case "violet": return Color.FromRgb(0x8B, 0x5C, 0xF6);
                case "green": return Color.FromRgb(0x22, 0xC5, 0x5E);
                case "orange": return Color.FromRgb(0xF5, 0x9E, 0x0B);
                case "pink": return Color.FromRgb(0xEC, 0x48, 0x99);
                case "teal": return Color.FromRgb(0x1F, 0xB5, 0xA0);
                case "white": return Color.FromRgb(0x94, 0xA3, 0xB8);
                default: return null;
            }
        }

        // Orden efectivo: los identificadores guardados (sin repetir ni desconocidos) y, al final, los que falten en el orden por defecto.
        internal static List<string> EffectiveOrder(IEnumerable<string> saved)
        {
            List<string> res = new List<string>();
            if (saved != null)
            {
                foreach (string id in saved)
                {
                    if (!string.IsNullOrEmpty(id) && Def(id) != null && !res.Contains(id))
                    {
                        res.Add(id);
                    }
                }
            }
            foreach (MenuRowDef d in Rows)
            {
                if (!res.Contains(d.Id))
                {
                    res.Add(d.Id);
                }
            }
            return res;
        }
    }

    // Envía un archivo a la Papelera de reciclaje (SHFileOperation, sin referencias extra).
    internal static class RecycleBin
    {
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        // En 32 bits la estructura va empaquetada a 1 byte; en 64 bits, con la alineación normal.
        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        private struct ShFileOp32
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileOp64
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation32(ref ShFileOp32 op);

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation64(ref ShFileOp64 op);

        // true si el archivo ya no existe tras la operación.
        internal static bool Delete(string path, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                {
                    return true; // ya no está
                }
                string from = path + "\0\0";
                ushort flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI;
                int rc;
                bool aborted;
                if (IntPtr.Size == 8)
                {
                    ShFileOp64 op = new ShFileOp64 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                    rc = SHFileOperation64(ref op);
                    aborted = op.fAnyOperationsAborted != 0;
                }
                else
                {
                    ShFileOp32 op = new ShFileOp32 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                    rc = SHFileOperation32(ref op);
                    aborted = op.fAnyOperationsAborted != 0;
                }
                if (rc != 0 || aborted)
                {
                    error = "SHFileOperation = 0x" + rc.ToString("X");
                    return !System.IO.File.Exists(path);
                }
                return !System.IO.File.Exists(path);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
