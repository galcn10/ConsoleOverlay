using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace ConsoleOverlay
{
    // Ayuda para logros pendientes: búsqueda de una guía en vídeo (yt-dlp + mpv, sin anuncios), búsqueda web y resumen con IA.
    // Todo es opcional y se ejecuta en segundo plano; si algo falla se avisa y el menú sigue igual.
    internal static class GuideHelp
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        // Carpeta de datos del complemento (la fija Plugin al arrancar) y ruta de yt-dlp elegida en los ajustes.
        public static string DataDir = "";
        public static string UserYtDlp = "";

        // Busca yt-dlp.exe: ruta de los ajustes, carpeta de datos, junto a mpv, PATH y sitios habituales.
        public static string FindYtDlp(string mpvPath, string userPath = null)
        {
            List<string> tries = new List<string>();
            try
            {
                string chosen = userPath ?? UserYtDlp;
                if (!string.IsNullOrWhiteSpace(chosen))
                {
                    string u = chosen.Trim().Trim('"');
                    tries.Add(Directory.Exists(u) ? Path.Combine(u, "yt-dlp.exe") : u);
                }
                if (!string.IsNullOrEmpty(DataDir))
                {
                    tries.Add(Path.Combine(DataDir, "yt-dlp.exe"));
                    tries.Add(Path.Combine(DataDir, "mpv", "yt-dlp.exe"));
                }
                if (!string.IsNullOrEmpty(mpvPath))
                {
                    tries.Add(Path.Combine(Path.GetDirectoryName(mpvPath) ?? "", "yt-dlp.exe"));
                }
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string p in path.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    tries.Add(Path.Combine(p.Trim().Trim('"'), "yt-dlp.exe"));
                }
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                tries.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", "yt-dlp.exe"));
                tries.Add(Path.Combine(home, "scoop", "apps", "yt-dlp", "current", "yt-dlp.exe"));
                tries.Add(Path.Combine(common, "chocolatey", "bin", "yt-dlp.exe"));
                foreach (string t in tries)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(t) && File.Exists(t))
                        {
                            return t;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        internal sealed class VideoHit
        {
            public string Id;
            public string Title;
            public string Channel;
            public double Duration;
            public int Score;
            public bool Local;     // el título parece estar en el idioma del menú
            public bool Guide;     // el título parece una guía o habla de logros/trofeos
            public bool GameMatch; // el título nombra el juego (la mayoría de sus palabras)
        }

        // Resultado de una búsqueda de guías: los vídeos (ya ordenados), la ruta de yt-dlp usada y, si no hay nada, el motivo.
        internal sealed class VideoSearch
        {
            public List<VideoHit> Hits = new List<VideoHit>();
            public string YtDlp;
            public string Error;
        }

        // Busca vídeos con yt-dlp (sin descargar nada) y devuelve los mejores, ya ordenados. Lista vacía si no hay.
        // Dos consultas a la vez (con y sin «achievement guide») para no esperar una detrás de otra; si ninguna trae un vídeo
        // del juego, se prueba con «trophy guide» y, por último, con una guía general de logros del juego.
        public static List<VideoHit> SearchVideos(string ytdlp, string game, string achievement, string description, string apiName = null)
        {
            // Nombre interno del logro (p. ej. «ACH_DIALOG_SKIPPER»): muchas veces es su nombre en inglés, que es como lo
            // titulan las guías aunque el juego esté traducido. Se usa para buscar y para reconocer el vídeo correcto.
            apiWords = ApiWords(apiName);
            string g = (game ?? "").Trim();
            string a = (achievement ?? "").Replace("\"", "").Trim();
            List<VideoHit> all = new List<VideoHit>();
            // Primero en el idioma del menú: una consulta con la palabra «guía» de ese idioma, a la vez que las otras dos. Los vídeos
            // en ese idioma suman puntos (ver Score), así que salen delante si los hay; si no, quedan los que haya en inglés.
            string local = LocalGuideWord();
            System.Threading.Tasks.Task<List<VideoHit>> t0 = System.Threading.Tasks.Task.Run(() =>
                local == null ? new List<VideoHit>() : SearchOne(ytdlp, (g + " \"" + a + "\" " + local).Trim(), g, a));
            System.Threading.Tasks.Task<List<VideoHit>> t1 = System.Threading.Tasks.Task.Run(() => SearchOne(ytdlp, (g + " " + a + " achievement guide").Trim(), g, a));
            // El nombre del logro va entre comillas en dos de las búsquedas: así se pide esa frase exacta, no palabras sueltas.
            System.Threading.Tasks.Task<List<VideoHit>> t2 = System.Threading.Tasks.Task.Run(() => SearchOne(ytdlp, (g + " \"" + a + "\"").Trim(), g, a));
            string api = apiWords.Count > 0 ? string.Join(" ", apiWords) : null;
            System.Threading.Tasks.Task<List<VideoHit>> t3 = System.Threading.Tasks.Task.Run(() =>
                api == null ? new List<VideoHit>() : SearchOne(ytdlp, (g + " " + api + " achievement guide").Trim(), g, a));
            try
            {
                System.Threading.Tasks.Task.WaitAll(t0, t1, t2, t3);
            }
            catch
            {
            }
            Merge(all, t0);
            Merge(all, t1);
            Merge(all, t2);
            Merge(all, t3);
            List<VideoHit> best = Best(all);
            if (best.Count == 0)
            {
                best = Best(SearchOne(ytdlp, (g + " " + a + " trophy guide").Trim(), g, a));
            }
            if (best.Count == 0 && g.Length > 0)
            {
                // Sin vídeo del logro concreto (pasa con nombres de logro traducidos): una guía general de los logros del juego.
                best = Best(SearchOne(ytdlp, g + " achievement guide", g, a));
            }
            return best;
        }

        // Palabras con las que se reconoce (y se busca) una guía en cada idioma del menú. La primera es la que se añade a la búsqueda.
        private static readonly Dictionary<string, string[]> LocalWords = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "es", new[] { "guía logro", "guía", "guia", "logro", "logros", "trofeo", "trofeos", "cómo", "español", "todos", "todas", "conseguir" } },
            { "fr", new[] { "guide succès", "succès", "trophée", "trophées", "comment", "soluce", "astuce", "tous", "toutes", "obtenir" } },
            { "de", new[] { "erfolg guide", "erfolg", "erfolge", "trophäe", "trophäen", "lösung", "deutsch", "alle", "freischalten" } },
            { "pt", new[] { "guia conquista", "guia", "conquista", "conquistas", "troféu", "troféus", "como", "todos", "todas", "detonado" } },
            { "it", new[] { "guida obiettivo", "guida", "obiettivo", "obiettivi", "trofeo", "trofei", "tutti", "tutte", "ita", "ottenere" } },
            { "ru", new[] { "достижение гайд", "гайд", "достижение", "достижения", "трофей", "как", "прохождение", "все" } },
            { "zh", new[] { "成就 攻略", "攻略", "成就", "奖杯", "全收集", "教程" } },
            { "zht", new[] { "成就 攻略", "攻略", "成就", "獎盃", "全收集", "教學" } },
            { "ja", new[] { "実績 攻略", "攻略", "実績", "トロフィー", "解除", "取り方" } },
            { "pl", new[] { "osiągnięcie poradnik", "poradnik", "osiągnięcie", "osiągnięcia", "trofeum", "jak", "wszystkie" } },
            { "tr", new[] { "başarım rehberi", "rehber", "rehberi", "başarım", "başarımlar", "nasıl", "tüm" } },
            { "ko", new[] { "도전과제 공략", "공략", "도전과제", "업적", "트로피" } },
            { "nl", new[] { "prestatie gids", "gids", "prestatie", "prestaties", "trofee", "alle", "behalen" } },
            { "uk", new[] { "досягнення гайд", "гайд", "досягнення", "трофей", "як", "проходження", "всі" } }
        };

        private static string[] LocalSet()
        {
            string code = (Loc.Current ?? "").Trim();
            string[] w;
            if (code.Length > 0 && LocalWords.TryGetValue(code, out w))
            {
                return w;
            }
            // Códigos con región («pt-BR», «zh-CN»): se prueba con la primera parte.
            int dash = code.IndexOfAny(new[] { '-', '_' });
            if (dash > 0 && LocalWords.TryGetValue(code.Substring(0, dash), out w))
            {
                return w;
            }
            return null;
        }

        // Palabras de búsqueda de una guía en el idioma del menú («guía logro»); null si el menú está en inglés o no hay lista.
        // Código de idioma para los subtítulos de YouTube (expresión de yt-dlp); null si el menú está en inglés.
        internal static string SubtitleLang()
        {
            string code = (Loc.Current ?? "").Trim().ToLowerInvariant();
            if (code.Length == 0 || code.StartsWith("en"))
            {
                return null;
            }
            if (code == "zht")
            {
                return "zh-Hant.*";
            }
            if (code == "zh")
            {
                return "zh-Hans.*";
            }
            int dash = code.IndexOfAny(new[] { '-', '_' });
            return (dash > 0 ? code.Substring(0, dash) : code) + ".*";
        }

        // Código ISO del idioma del menú, para servicios externos («zht» es un código propio del complemento).
        internal static string IsoLang()
        {
            string code = (Loc.Current ?? "es").Trim().ToLowerInvariant();
            return code == "zht" ? "zh-TW" : code == "zh" ? "zh-CN" : code;
        }

        // Región de DuckDuckGo para el idioma del menú (parámetro kl); null = sin región.
        internal static string SearchRegion()
        {
            switch ((Loc.Current ?? "").Trim().ToLowerInvariant())
            {
                case "es": return "es-es";
                case "en": return "us-en";
                case "fr": return "fr-fr";
                case "de": return "de-de";
                case "pt": return "pt-pt";
                case "it": return "it-it";
                case "ru": return "ru-ru";
                case "zh": return "cn-zh";
                case "zht": return "tw-tzh";
                case "ja": return "jp-jp";
                case "pl": return "pl-pl";
                case "tr": return "tr-tr";
                case "ko": return "kr-kr";
                case "nl": return "nl-nl";
                case "uk": return "ua-uk";
                default: return null;
            }
        }

        internal static string LocalGuideWord()
        {
            string[] w = LocalSet();
            return w != null && w.Length > 0 ? w[0] : null;
        }

        // Palabras del nombre interno del logro de la búsqueda en curso (vacío si no dice nada, p. ej. «ACH_01»).
        private static List<string> apiWords = new List<string>();

        private static readonly HashSet<string> ApiNoise = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ach", "achi", "achievement", "achievements", "trophy", "trophies", "steam", "stat", "stats", "new", "name", "the", "and", "for"
        };

        private static List<string> ApiWords(string apiName)
        {
            List<string> res = new List<string>();
            try
            {
                if (string.IsNullOrWhiteSpace(apiName))
                {
                    return res;
                }
                // «DialogSkipper» -> «Dialog Skipper»; después se parte por todo lo que no sea letra.
                string spaced = Regex.Replace(apiName, "([a-z])([A-Z])", "$1 $2");
                foreach (string raw in Regex.Split(spaced, "[^A-Za-z]+"))
                {
                    string w = raw.ToLowerInvariant();
                    if (w.Length >= 3 && !ApiNoise.Contains(w) && !res.Contains(w))
                    {
                        res.Add(w);
                    }
                }
                // Con menos de 5 letras en total no es un nombre: es un código.
                if (res.Sum(x => x.Length) < 5)
                {
                    res.Clear();
                }
            }
            catch
            {
                res.Clear();
            }
            return res;
        }

        private static void Merge(List<VideoHit> all, System.Threading.Tasks.Task<List<VideoHit>> t)
        {
            try
            {
                if (t.Status != System.Threading.Tasks.TaskStatus.RanToCompletion || t.Result == null)
                {
                    return;
                }
                foreach (VideoHit h in t.Result)
                {
                    if (!all.Any(x => x.Id == h.Id))
                    {
                        all.Add(h);
                    }
                }
            }
            catch
            {
            }
        }

        // Los tres mejores. Solo valen los vídeos cuyo título nombra el juego: sin eso, el resultado suele ser de otro juego.
        private static List<VideoHit> Best(List<VideoHit> hits)
        {
            // Además, tiene que parecer una guía: si no hay ninguna, mejor decir que no se encontró que poner un vídeo cualquiera.
            return hits.Where(h => h.Score > 0 && h.GameMatch && h.Guide).OrderByDescending(h => h.Score).Take(3).ToList();
        }

        private static List<VideoHit> SearchOne(string ytdlp, string query, string game, string achievement)
        {
            List<VideoHit> hits = new List<VideoHit>();
            ProcessStartInfo psi = new ProcessStartInfo(ytdlp)
            {
                Arguments = "--flat-playlist --dump-json --no-warnings --playlist-end 8 \"ytsearch8:" + query.Replace("\\", "").Replace("\"", "\\\"") + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (Process p = Process.Start(psi))
            {
                // Se lee la salida en paralelo para que el proceso no se bloquee con el búfer lleno.
                System.Threading.Tasks.Task<string> errTask = System.Threading.Tasks.Task.Run(() => p.StandardError.ReadToEnd());
                System.Threading.Tasks.Task<string> outTask = System.Threading.Tasks.Task.Run(() => p.StandardOutput.ReadToEnd());
                if (!p.WaitForExit(25000))
                {
                    try
                    {
                        p.Kill();
                    }
                    catch
                    {
                    }
                    logger.Warn("yt-dlp: la búsqueda tardó más de 25 s («" + query + "»).");
                    try
                    {
                        System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { outTask, errTask }, 2000);
                    }
                    catch
                    {
                    }
                    return hits;
                }
                // Se esperan las dos lecturas antes de cerrar el proceso (si no, la de errores fallaba al terminar el «using»).
                try
                {
                    System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { outTask, errTask }, 5000);
                }
                catch
                {
                }
                string output = outTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? outTask.Result : "";
                foreach (string line in output.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        Dictionary<string, object> d = Serialization.FromJson<Dictionary<string, object>>(line.Trim());
                        if (d == null)
                        {
                            continue;
                        }
                        VideoHit h = new VideoHit
                        {
                            Id = Str(d, "id"),
                            Title = Str(d, "title"),
                            Channel = Str(d, "channel") ?? Str(d, "uploader") ?? ""
                        };
                        double dur;
                        double.TryParse(Str(d, "duration") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
                        h.Duration = dur;
                        if (!string.IsNullOrEmpty(h.Id) && !string.IsNullOrEmpty(h.Title))
                        {
                            h.Score = Score(h, game, achievement);
                            hits.Add(h);
                        }
                    }
                    catch
                    {
                    }
                }
                if (hits.Count == 0)
                {
                    logger.Info("yt-dlp sin resultados para «" + query + "». Código: " + p.ExitCode + ", salida: " + Trunc(output, 120).Replace("\n", " ") + " | Error: " + Trunc(errTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? errTask.Result : "", 300));
                }
            }
            return hits;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return null;
        }

        private static string Trunc(string s, int n)
        {
            s = s ?? "";
            return s.Length > n ? s.Substring(0, n) : s;
        }

        private static readonly Regex Words = new Regex(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

        // Palabras del nombre de un juego que no lo identifican (artículos, ediciones).
        private static readonly HashSet<string> GameNoise = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "edition", "remastered", "remaster", "definitive", "complete", "deluxe", "game", "year", "goty", "ultimate"
        };

        private static HashSet<string> Tokens(string s)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Words.Matches(s ?? ""))
            {
                if (m.Value.Length > 2)
                {
                    set.Add(m.Value);
                }
            }
            return set;
        }

        // Puntúa un resultado: que el título nombre el logro y el juego, que dure lo razonable (1-15 min) y que parezca una guía.
        private static int Score(VideoHit h, string game, string achievement)
        {
            string title = (h.Title ?? "").ToLowerInvariant();
            HashSet<string> t = Tokens(title);
            HashSet<string> ach = Tokens(achievement);
            HashSet<string> gm = Tokens(game);
            gm.ExceptWith(GameNoise);
            int s = 0;
            // Parte del nombre del logro que aparece en el título (0..1). En chino, japonés o coreano no hay espacios entre palabras:
            // ahí cuenta que el nombre entero esté dentro del título.
            double achPart = 0;
            if (ach.Count > 0)
            {
                achPart = (double)ach.Count(w => t.Contains(w)) / ach.Count;
            }
            string achWhole = (achievement ?? "").Trim().ToLowerInvariant();
            if (achPart < 1 && achWhole.Length >= 2 && title.Contains(achWhole))
            {
                achPart = 1;
            }
            // El nombre interno (en inglés) vale igual que el nombre traducido: cuenta el que más coincida.
            List<string> aw = apiWords;
            if (aw != null && aw.Count > 0)
            {
                double apiPart = (double)aw.Count(w => t.Contains(w)) / aw.Count;
                if (apiPart > achPart)
                {
                    achPart = apiPart;
                }
            }
            s += (int)(60.0 * achPart);
            int gameHit = 0;
            if (gm.Count > 0)
            {
                int hit = gm.Count(w => t.Contains(w));
                gameHit = hit;
                s += (int)(25.0 * hit / gm.Count);
                // El título es del juego si nombra al menos la mitad de sus palabras, o alguna de ellas junto con alguna del logro
                // (así no se cuelan vídeos de otra entrega de la misma saga).
                h.GameMatch = hit * 2 >= gm.Count || (hit > 0 && achPart > 0);
            }
            else
            {
                h.GameMatch = true;
            }
            // ¿Parece una guía? Si el título dice «logro», «trofeo» o «achievement» suma más; si no dice nada de guía, resta:
            // un vídeo que solo comparte palabras con el nombre del logro (un resumen, un meme) no es lo que se busca.
            bool aboutAch = title.Contains("achievement") || title.Contains("trophy") || title.Contains("logro") || title.Contains("trofeo") ||
                            title.Contains("succès") || title.Contains("erfolg") || title.Contains("conquista") || title.Contains("obiettivo") ||
                            title.Contains("достижени") || title.Contains("成就") || title.Contains("実績") || title.Contains("トロフィー") ||
                            title.Contains("osiągnię") || title.Contains("başarım") || title.Contains("도전과제") || title.Contains("업적") ||
                            title.Contains("prestatie") || title.Contains("досягненн") || title.Contains("獎盃") || title.Contains("奖杯");
            bool guideLike = title.Contains("guide") || title.Contains("guía") || title.Contains("guia") || title.Contains("how to") ||
                             title.Contains("cómo") || title.Contains("como ") || title.Contains("walkthrough") || title.Contains("tutorial") ||
                             title.Contains("guida") || title.Contains("lösung") || title.Contains("soluce") || title.Contains("гайд") ||
                             title.Contains("攻略") || title.Contains("공략") || title.Contains("poradnik") || title.Contains("rehber") ||
                             title.Contains("gids") || title.Contains("locations") || title.Contains("100%");
            // Vídeos que no son guías aunque nombren el juego o el logro: unboxing, tráileres, análisis, reacciones, directos...
            // Palabras sueltas (se comparan como palabra entera, para no confundir «live» con «alive» u «ost» con «lost»)
            // y frases (se buscan tal cual).
            string[] junkWords = { "unboxing", "trailer", "tráiler", "review", "reaction", "reacción", "reaccion", "preorder", "reserva",
                                   "live", "directo", "stream", "ost", "soundtrack", "music", "anuncio", "announcement", "análisis" };
            string[] junkPhrases = { "desempaquet", "pre-order", "edición coleccionista", "edicion coleccionista", "collector's edition",
                                     "collectors edition", "limited edition", "edición limitada", "should we be worried",
                                     "first impressions", "primeras impresiones" };
            bool isJunk = junkWords.Any(w => t.Contains(w)) || junkPhrases.Any(p => title.Contains(p));
            h.Guide = !isJunk && (aboutAch || guideLike || title.Contains("conseguir") || title.Contains("location") || title.Contains("ubicaci"));
            if (isJunk)
            {
                s -= 60;
            }
            if (aboutAch)
            {
                s += 25;
            }
            else if (guideLike)
            {
                s += 10;
            }
            else
            {
                s -= 20;
            }
            // Vídeo en el idioma del menú: por delante de los demás a igualdad de lo demás.
            string[] local = LocalSet();
            if (local != null)
            {
                for (int i = 1; i < local.Length; i++)
                {
                    string lw = local[i];
                    // Alfabeto latino: palabra entera; otros (cirílico, chino, japonés, coreano): basta con que aparezca.
                    bool found = lw.Length > 0 && lw[0] < 0x250 ? t.Contains(lw) : title.Contains(lw);
                    if (found)
                    {
                        s += 30;
                        h.Local = true;
                        break;
                    }
                }
                // En idiomas con otro alfabeto (ruso, ucraniano, chino, japonés, coreano) el título del juego se escribe distinto y
                // nunca coincide con el de la biblioteca: ahí, un vídeo en ese idioma que nombra al menos medio logro vale como
                // vídeo del juego. En los de alfabeto latino se sigue pidiendo además alguna palabra del nombre del juego.
                string lc = (Loc.Current ?? "").ToLowerInvariant();
                bool otherScript = lc == "ru" || lc == "uk" || lc == "zh" || lc == "zht" || lc == "ja" || lc == "ko";
                if (h.Local && achPart >= 0.5 && (otherScript || gameHit > 0))
                {
                    h.GameMatch = true;
                }
            }
            if (h.Duration > 0)
            {
                if (h.Duration >= 45 && h.Duration <= 900)
                {
                    s += 10;
                }
                else if (h.Duration > 2400)
                {
                    s -= 25; // vídeos larguísimos (guías completas, directos)
                }
            }
            if (title.Contains("walkthrough") && ach.Count > 0 && ach.Count(w => t.Contains(w)) == 0)
            {
                s -= 15;
            }
            return s;
        }

        // Pide a la IA unos pasos orientativos. Devuelve null si no hay servicio, red o respuesta. Solo se envían los nombres del juego,
        // del logro y su descripción.
        public static string AskAi(string url, string game, string name, string desc)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                string body = Serialization.ToJson(new Dictionary<string, string>
                {
                    { "game", game ?? "" },
                    { "name", name ?? "" },
                    { "desc", desc ?? "" },
                    { "lang", IsoLang() }
                });
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url.Trim());
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.UserAgent = "ConsoleOverlay";
                req.Timeout = 25000;
                req.ReadWriteTimeout = 25000;
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentLength = data.Length;
                using (Stream rs = req.GetRequestStream())
                {
                    rs.Write(data, 0, data.Length);
                }
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    Dictionary<string, object> d = Serialization.FromJson<Dictionary<string, object>>(json);
                    string text = d != null ? Str(d, "text") : null;
                    return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
                }
            }
            catch (Exception ex)
            {
                logger.Warn("Resumen con IA no disponible: " + ex.Message);
                return null;
            }
        }
    }
}
