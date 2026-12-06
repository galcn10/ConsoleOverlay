using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using Playnite.SDK;

namespace ConsoleOverlay
{
    // Consulta cuál es la versión más nueva publicada. Solo lee el installer.yaml del proyecto en GitHub
    // (una petición web normal, sin datos del usuario) y no descarga ni instala nada.
    internal static class UpdateChecker
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public const string ManifestUrl = "https://raw.githubusercontent.com/galcn10/ConsoleOverlay/main/installer.yaml";
        public const string ReleasesUrl = "https://github.com/galcn10/ConsoleOverlay/releases/latest";

        // Devuelve la versión más alta que figura en el manifiesto, o null si no se ha podido saber.
        public static Version FetchLatest()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ManifestUrl);
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.UserAgent = "ConsoleOverlay-update-check";
                using (WebResponse resp = req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader r = new StreamReader(s))
                {
                    char[] buf = new char[200000];
                    int n = r.Read(buf, 0, buf.Length);
                    string text = new string(buf, 0, Math.Max(0, n));
                    Version best = null;
                    foreach (Match m in Regex.Matches(text, @"^\s*-\s*Version:\s*(\d+\.\d+\.\d+(?:\.\d+)?)\s*$", RegexOptions.Multiline))
                    {
                        Version v;
                        if (Version.TryParse(m.Groups[1].Value, out v) && (best == null || v > best))
                        {
                            best = v;
                        }
                    }
                    return best;
                }
            }
            catch (Exception ex)
            {
                logger.Info("Aviso de versión: no se pudo consultar GitHub (" + ex.GetType().Name + ").");
                return null;
            }
        }

        // La versión instalada, solo con tres cifras (1.3.6), para compararla con la publicada.
        public static Version Installed(Version assembly)
        {
            return new Version(assembly.Major, assembly.Minor, Math.Max(0, assembly.Build));
        }
    }
}
