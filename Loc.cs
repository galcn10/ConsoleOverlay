using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Playnite.SDK;

namespace ConsoleOverlay
{
    public sealed class LangOption
    {
        public string Code { get; set; }
        public string Name { get; set; }
    }

    // ----------------------------------------------------------------------
    // Idiomas. El texto original (en español) hace de clave: si falta una traducción se ve en español.
    // Cada idioma se puede ampliar o corregir con un archivo de texto en
    //   <datos del plugin>\lang\<código>.txt     (una traducción por línea:  original <TAB> traducción)
    // sin recompilar. \n dentro de una línea es un salto de línea.
    // ----------------------------------------------------------------------
    internal static class Loc
    {
        public static readonly string[][] Languages =
        {
            new[] { "es", "Español" },
            new[] { "en", "English" },
            new[] { "fr", "Français" },
            new[] { "de", "Deutsch" },
            new[] { "pt", "Português" },
            new[] { "it", "Italiano" },
            new[] { "ru", "Русский" },
            new[] { "zh", "简体中文" },
            new[] { "ja", "日本語" },
            new[] { "pl", "Polski (beta)" },
            new[] { "tr", "Türkçe (beta)" },
            new[] { "ko", "한국어 (beta)" },
            new[] { "nl", "Nederlands (beta)" },
            new[] { "uk", "Українська (beta)" },
            new[] { "zht", "繁體中文 (beta)" }
        };

        // Idioma de la propia aplicación (Playnite), p. ej. "es_ES". Lo informa el plugin al arrancar.
        public static string HostLanguage { get; set; }

        private static Dictionary<string, string> map;
        public static string Current { get; private set; } = "es";

        // code: "auto" (idioma de Playnite, y si no, el de Windows) o uno de los códigos de la lista.
        public static void Init(string dataPath, string code)
        {
            string lang = Resolve(code);
            Current = lang;
            Dictionary<string, string> m = null;
            if (lang != "es")
            {
                m = new Dictionary<string, string>(Lang.For(lang) ?? new Dictionary<string, string>());
                try
                {
                    string file = Path.Combine(dataPath ?? "", "lang", lang + ".txt");
                    if (File.Exists(file))
                    {
                        foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                        {
                            if (line.Length == 0 || line[0] == '#')
                            {
                                continue;
                            }
                            int tab = line.IndexOf('\t');
                            if (tab > 0)
                            {
                                m[line.Substring(0, tab).Replace("\\n", "\n")] = line.Substring(tab + 1).Replace("\\n", "\n");
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            map = m;
        }

        public static string Resolve(string code)
        {
            string c = (code ?? "auto").Trim().ToLowerInvariant();
            if (c == "auto" || c.Length == 0)
            {
                c = null;
                // 1) el idioma de Playnite; 2) el de Windows; 3) inglés.
                try
                {
                    string h = (HostLanguage ?? "").Trim().ToLowerInvariant();
                    if (IsTraditionalChinese(h))
                    {
                        h = "zht";
                    }
                    int cut = h.IndexOfAny(new[] { '_', '-' });
                    if (cut > 0)
                    {
                        h = h.Substring(0, cut);
                    }
                    if (h.Length >= 2 && h.Length <= 3)
                    {
                        c = h;
                    }
                }
                catch
                {
                }
                if (c == null)
                {
                    try
                    {
                        c = IsTraditionalChinese(CultureInfo.CurrentUICulture.Name.ToLowerInvariant())
                            ? "zht"
                            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                    }
                    catch
                    {
                        c = "en";
                    }
                }
            }
            foreach (string[] l in Languages)
            {
                if (l[0] == c)
                {
                    return c;
                }
            }
            return c == "gl" || c == "ca" ? "es" : "en";
        }

        // zh-TW, zh-HK, zh-MO, zh-Hant…: chino tradicional.
        private static bool IsTraditionalChinese(string name)
        {
            return name.StartsWith("zh") && (name.Contains("tw") || name.Contains("hk") || name.Contains("mo") || name.Contains("hant"));
        }

        public static string T(string es)
        {
            string v;
            if (map != null && es != null && map.TryGetValue(es, out v) && !string.IsNullOrEmpty(v))
            {
                return v;
            }
            LogMissing(es);
            return es;
        }

        // Con el «Modo diagnóstico» activo, deja en el log (una sola vez por texto) cada texto que se muestra
        // sin traducir en el idioma elegido: así un extensions.log basta para encontrar las claves que faltan.
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly HashSet<string> missingLogged = new HashSet<string>();
        private static readonly HashSet<string> notTranslated = new HashSet<string>
        {
            "Ctrl", "Alt", "Shift", "Win", "Auto", "Xbox", "PlayStation", "Nintendo", "anticheat"
        };

        private static void LogMissing(string es)
        {
            try
            {
                if (!Diag.Enabled || Current == "es" || string.IsNullOrWhiteSpace(es) || notTranslated.Contains(es))
                {
                    return;
                }
                // Solo textos con al menos una palabra de 3 letras (se ignoran cifras, símbolos y nombres de teclas sueltos).
                bool word = false;
                int run = 0;
                foreach (char c in es)
                {
                    run = char.IsLetter(c) ? run + 1 : 0;
                    if (run >= 3)
                    {
                        word = true;
                        break;
                    }
                }
                if (!word)
                {
                    return;
                }
                lock (missingLogged)
                {
                    if (!missingLogged.Add(es))
                    {
                        return;
                    }
                }
                logger.Info("Falta traducción [" + Current + "]: «" + (es.Length > 120 ? es.Substring(0, 120) + "…" : es).Replace("\n", "\\n") + "»");
            }
            catch
            {
            }
        }

        public static string T(string es, params object[] args)
        {
            try
            {
                return string.Format(T(es), args);
            }
            catch (FormatException)
            {
                return es;
            }
        }
    }
}
