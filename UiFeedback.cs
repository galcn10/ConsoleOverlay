using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ConsoleOverlay
{
    // Sonidos del menú y vibración del mando.
    // Los sonidos salen de un proceso auxiliar (PowerShell) con su propia sesión de audio: así el silenciado de la
    // música de Playnite no les afecta, y no hace falta silenciar ni desilenciar nada por cada sonido.
    internal static class UiFeedback
    {
        internal enum Kind { Open, Move, Accept, Back, Trophy }

        // Diagnóstico: el plugin conecta esto con su logger.
        internal static Action<string> Log = _ => { };

        // Carpeta de datos del plugin (aquí se guardan los WAV).
        internal static string DataDir;

        internal static bool Animations = true;
        internal static bool Sounds = true;
        internal static bool Vibration = true;

        private static int volume = 60;
        private static bool wavsDirty = true;
        private static readonly object sync = new object();
        private static Process helper;
        private static Timer stopTimer;
        private static volatile bool helperReady;
        private static readonly DateTime[] lastPlay = new DateTime[4];

        internal static void Apply(bool animations, bool sounds, int soundVolume, bool vibration)
        {
            lock (sync)
            {
                Animations = animations;
                Sounds = sounds;
                Vibration = vibration;
                int v = Math.Max(0, Math.Min(100, soundVolume));
                if (v != volume)
                {
                    volume = v;
                    wavsDirty = true;
                    StopHelperLocked();
                }
            }
            Prewarm();
        }

        // Arranca el auxiliar de sonido antes de abrir el menú, para que el primer sonido no llegue tarde.
        internal static void Prewarm()
        {
            if (!Sounds)
            {
                return;
            }
            Task.Run(() =>
            {
                lock (sync)
                {
                    if (helper == null || helper.HasExited)
                    {
                        StartHelperLocked();
                    }
                }
            });
        }

        internal static void Play(Kind kind)
        {
            if (!Sounds)
            {
                return;
            }
            // Mientras el auxiliar no esté listo no se encola nada: así no suena una ráfaga de golpe al arrancar.
            if (!helperReady)
            {
                Prewarm();
                return;
            }
            int k = (int)kind;
            DateTime now = DateTime.UtcNow;
            if ((now - lastPlay[k]).TotalMilliseconds < 60)
            {
                return;
            }
            lastPlay[k] = now;
            string name = kind.ToString().ToLowerInvariant();
            Task.Run(() =>
            {
                try
                {
                    lock (sync)
                    {
                        if (helper == null || helper.HasExited)
                        {
                            return;
                        }
                        helper.StandardInput.WriteLine(name);
                        helper.StandardInput.Flush();
                    }
                }
                catch (Exception ex)
                {
                    Log("Sonido auxiliar: error al enviar " + name + ": " + ex.Message);
                    lock (sync)
                    {
                        StopHelperLocked();
                    }
                }
            });
        }

        // Al cerrar Playnite se para el proceso auxiliar.
        internal static void Shutdown()
        {
            lock (sync)
            {
                StopHelperLocked();
            }
        }

        private static void StartHelperLocked()
        {
            try
            {
                if (string.IsNullOrEmpty(DataDir))
                {
                    Log("Sonido auxiliar: no hay carpeta de datos del plugin.");
                    return;
                }
                string dir = Path.Combine(DataDir, "sounds");
                Directory.CreateDirectory(dir);
                if (wavsDirty)
                {
                    foreach (Kind k in Enum.GetValues(typeof(Kind)))
                    {
                        File.WriteAllBytes(Path.Combine(dir, k.ToString().ToLowerInvariant() + ".wav"), Synth(k, volume / 100.0));
                    }
                    wavsDirty = false;
                }

                // Un WAV de silencio (80 ms) para «calentar» el reproductor: la primera reproducción real de un SoundPlayer
                // tarda (inicia el dispositivo de audio y compila código), y eso se notaba como sonidos lentos al empezar.
                File.WriteAllBytes(Path.Combine(dir, "warm.wav"), SilentWav(22050, 80));

                string script =
                    "$ErrorActionPreference = 'SilentlyContinue'\n" +
                    "Add-Type -AssemblyName System.Media\n" +
                    "$dir = '" + dir.Replace("'", "''") + "'\n" +
                    "$p = @{}\n" +
                    "foreach ($k in 'open','move','accept','back') {\n" +
                    "  $sp = New-Object System.Media.SoundPlayer (Join-Path $dir ($k + '.wav'))\n" +
                    "  $sp.Load()\n" +
                    "  $p[$k] = $sp\n" +
                    "}\n" +
                    "$w = New-Object System.Media.SoundPlayer (Join-Path $dir 'warm.wav')\n" +
                    "$w.Load()\n" +
                    "$w.PlaySync()\n" +
                    "$p['move'].Load()\n" +
                    "[Console]::Out.WriteLine('ready')\n" +
                    "[Console]::Out.Flush()\n" +
                    "while ($true) {\n" +
                    "  $line = [Console]::In.ReadLine()\n" +
                    "  if ($line -eq $null) { break }\n" +
                    "  if ($p.ContainsKey($line)) { $p[$line].Play() }\n" +
                    "}\n";
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                helperReady = false;
                helper = Process.Start(psi);
                helper.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == "ready")
                    {
                        helperReady = true;
                    }
                };
                helper.BeginOutputReadLine();
                Log("Sonido auxiliar iniciado (PID " + helper.Id + ")");
            }
            catch (Exception ex)
            {
                helper = null;
                Log("Sonido auxiliar no disponible: " + ex.Message);
            }
        }

        private static byte[] SilentWav(int rate, int ms)
        {
            int samples = rate * ms / 1000;
            int dataBytes = samples * 2;
            using (MemoryStream ms2 = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(ms2))
            {
                w.Write(new[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataBytes);
                w.Write(new[] { 'W', 'A', 'V', 'E' });
                w.Write(new[] { 'f', 'm', 't', ' ' });
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(rate);
                w.Write(rate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(new[] { 'd', 'a', 't', 'a' });
                w.Write(dataBytes);
                w.Write(new byte[dataBytes]);
                w.Flush();
                return ms2.ToArray();
            }
        }

        private static void StopHelperLocked()
        {
            try
            {
                if (helper != null && !helper.HasExited)
                {
                    helper.Kill();
                }
            }
            catch
            {
            }
            helper = null;
            helperReady = false;
        }

        // Vibración corta de ambos motores. Solo llega a mandos XInput.
        internal static void Pulse(int ms, double strength)
        {
            if (!Vibration)
            {
                return;
            }
            ushort s = (ushort)(Math.Max(0, Math.Min(1, strength)) * 65535);
            try
            {
                uint first = 1;
                for (uint user = 0; user < 4; user++)
                {
                    XInputVibration v = new XInputVibration { LeftMotorSpeed = s, RightMotorSpeed = s };
                    uint r = XInputSetState(user, ref v);
                    if (user == 0 || r == 0)
                    {
                        first = r;
                    }
                    if (r == 0)
                    {
                        Log("Vibración: mando XInput " + user + " responde (0 = correcto)");
                    }
                }
                if (first != 0)
                {
                    Log("Vibración: ningún mando XInput aceptó la orden (código " + first + "; 1167 = no conectado)");
                }
                lock (sync)
                {
                    if (stopTimer != null)
                    {
                        stopTimer.Dispose();
                    }
                    stopTimer = new Timer(_ => Stop(), null, ms, Timeout.Infinite);
                }
            }
            catch (DllNotFoundException ex)
            {
                Log("Vibración: no se encuentra xinput1_4.dll: " + ex.Message);
            }
            catch (EntryPointNotFoundException ex)
            {
                Log("Vibración: XInputSetState no disponible: " + ex.Message);
            }
        }

        private static void Stop()
        {
            try
            {
                for (uint user = 0; user < 4; user++)
                {
                    XInputVibration off = new XInputVibration();
                    XInputSetState(user, ref off);
                }
            }
            catch
            {
            }
        }

        // Sonido de apertura moderno y suave (al estilo de las consolas actuales): un soplo de aire que sube, dos notas de «cristal»
        // con armónicos y un eco corto que le da espacio. Se sintetiza a 44,1 kHz y se normaliza para que no sature.
        private static short[] SynthOpen(int rate, double gain)
        {
            int total = (int)(rate * 0.80);
            double[] mix = new double[total];

            // 1) Dos notas de cristal: Re5 y La5, con segundo y tercer armónico y ataque suave.
            double[][] bells = { new double[] { 587.33, 0.00, 0.30 }, new double[] { 880.0, 0.12, 0.26 } };
            foreach (double[] bl in bells)
            {
                int start = (int)(rate * bl[1]);
                int len = (int)(rate * 0.50);
                for (int i = 0; i < len && start + i < total; i++)
                {
                    double t = i / (double)rate;
                    double attack = Math.Min(1.0, t / 0.012);
                    double decay = Math.Exp(-t / 0.11);
                    double tone = Math.Sin(2 * Math.PI * bl[0] * t)
                                + 0.30 * Math.Sin(2 * Math.PI * bl[0] * 2.0 * t) * Math.Exp(-t / 0.08)
                                + 0.12 * Math.Sin(2 * Math.PI * bl[0] * 3.01 * t) * Math.Exp(-t / 0.05);
                    mix[start + i] += tone * attack * decay * bl[2];
                }
            }

            // 2) Eco corto (dos repeticiones) para dar sensación de espacio.
            double[] dry = (double[])mix.Clone();
            int d1 = (int)(rate * 0.11);
            int d2 = (int)(rate * 0.23);
            for (int i = 0; i < total; i++)
            {
                if (i >= d1) mix[i] += dry[i - d1] * 0.22;
                if (i >= d2) mix[i] += dry[i - d2] * 0.10;
            }

            double peak = 0.0001;
            foreach (double v in mix)
            {
                peak = Math.Max(peak, Math.Abs(v));
            }
            double scale = 0.26 * gain / peak;
            short[] pcm = new short[total];
            int fade = (int)(rate * 0.12);
            for (int i = 0; i < total; i++)
            {
                double f = i > total - fade ? (total - i) / (double)fade : 1.0;
                pcm[i] = (short)(mix[i] * scale * f * 32767);
            }
            return pcm;
        }

        // Sonidos de navegación suaves, al estilo de las consolas actuales: notas de «cristal» cortas, sin ataque seco, con una caída
        // rápida y un eco muy leve. Cada nota: frecuencia (Hz), inicio (ms), constante de caída (ms), nivel.
        private static short[] SynthSoft(Kind kind, int rate, double gain)
        {
            double[][] notes;
            double target;
            switch (kind)
            {
                case Kind.Accept:
                    notes = new[] { new double[] { 659.25, 0, 70, 1.0 }, new double[] { 987.77, 75, 90, 0.9 } };
                    target = 0.20;
                    break;
                case Kind.Back:
                    notes = new[] { new double[] { 587.33, 0, 55, 1.0 }, new double[] { 440.0, 70, 80, 0.8 } };
                    target = 0.17;
                    break;
                default:
                    notes = new[] { new double[] { 784.0, 0, 28, 1.0 } };
                    target = 0.13;
                    break;
            }
            int total = 0;
            foreach (double[] n in notes)
            {
                total = Math.Max(total, (int)(rate * (n[1] + n[2] * 6) / 1000.0));
            }
            total += (int)(rate * 0.09);
            double[] mix = new double[total];
            foreach (double[] n in notes)
            {
                int start = (int)(rate * n[1] / 1000.0);
                int len = (int)(rate * n[2] * 6 / 1000.0);
                for (int i = 0; i < len && start + i < total; i++)
                {
                    double t = i / (double)rate;
                    double attack = Math.Min(1.0, t / 0.007);
                    attack = attack * attack * (3 - 2 * attack);
                    double decay = Math.Exp(-t / (n[2] / 1000.0));
                    double tone = Math.Sin(2 * Math.PI * n[0] * t) + 0.16 * Math.Sin(2 * Math.PI * n[0] * 2.0 * t) * Math.Exp(-t / 0.03);
                    mix[start + i] += tone * attack * decay * n[3];
                }
            }
            double[] dry = (double[])mix.Clone();
            int d1 = (int)(rate * 0.085);
            for (int i = d1; i < total; i++)
            {
                mix[i] += dry[i - d1] * 0.18;
            }
            double peak = 0.0001;
            foreach (double v in mix)
            {
                peak = Math.Max(peak, Math.Abs(v));
            }
            double scale = target * gain / peak;
            short[] pcm = new short[total];
            int fade = (int)(rate * 0.06);
            for (int i = 0; i < total; i++)
            {
                double f = i > total - fade ? (total - i) / (double)fade : 1.0;
                pcm[i] = (short)(mix[i] * scale * f * 32767);
            }
            return pcm;
        }

        // Sonido de trofeo: tres notas de campanilla que suben (Sol5, Si5, Re6) con brillo y un eco largo; cálido y breve.
        private static short[] SynthTrophy(int rate, double gain)
        {
            int total = (int)(rate * 1.25);
            double[] mix = new double[total];
            double[][] bells = { new double[] { 784.0, 0.00, 0.30 }, new double[] { 987.77, 0.11, 0.28 }, new double[] { 1174.66, 0.23, 0.34 } };
            foreach (double[] bl in bells)
            {
                int start = (int)(rate * bl[1]);
                int len = (int)(rate * 0.9);
                for (int i = 0; i < len && start + i < total; i++)
                {
                    double t = i / (double)rate;
                    double attack = Math.Min(1.0, t / 0.006);
                    double decay = Math.Exp(-t / 0.22);
                    double tone = Math.Sin(2 * Math.PI * bl[0] * t)
                                + 0.35 * Math.Sin(2 * Math.PI * bl[0] * 2.0 * t) * Math.Exp(-t / 0.12)
                                + 0.18 * Math.Sin(2 * Math.PI * bl[0] * 3.0 * t) * Math.Exp(-t / 0.07)
                                + 0.08 * Math.Sin(2 * Math.PI * bl[0] * 5.4 * t) * Math.Exp(-t / 0.04);
                    mix[start + i] += tone * attack * decay * bl[2];
                }
            }
            double[] dry = (double[])mix.Clone();
            int d1 = (int)(rate * 0.14);
            int d2 = (int)(rate * 0.29);
            for (int i = 0; i < total; i++)
            {
                if (i >= d1) mix[i] += dry[i - d1] * 0.30;
                if (i >= d2) mix[i] += dry[i - d2] * 0.15;
            }
            double peak = 0.0001;
            foreach (double v in mix)
            {
                peak = Math.Max(peak, Math.Abs(v));
            }
            double scale = 0.30 * gain / peak;
            short[] pcm = new short[total];
            int fade = (int)(rate * 0.08);
            for (int i = 0; i < total; i++)
            {
                double f = i > total - fade ? (total - i) / (double)fade : 1.0;
                pcm[i] = (short)(mix[i] * scale * f * 32767);
            }
            return pcm;
        }

        // Notas cortas con caída rápida. Frecuencias en Hz, duración en ms.
        private static byte[] Synth(Kind kind, double gain)
        {
            int rate = 22050;
            short[] pcm;
            if (kind == Kind.Open)
            {
                rate = 44100;
                pcm = SynthOpen(rate, gain);
            }
            else if (kind == Kind.Trophy)
            {
                rate = 44100;
                pcm = SynthTrophy(rate, gain);
            }
            else
            {
                rate = 44100;
                pcm = SynthSoft(kind, rate, gain);
            }

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                int dataBytes = pcm.Length * 2;
                w.Write(new[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataBytes);
                w.Write(new[] { 'W', 'A', 'V', 'E' });
                w.Write(new[] { 'f', 'm', 't', ' ' });
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(rate);
                w.Write(rate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(new[] { 'd', 'a', 't', 'a' });
                w.Write(dataBytes);
                foreach (short s in pcm)
                {
                    w.Write(s);
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputVibration
        {
            public ushort LeftMotorSpeed;
            public ushort RightMotorSpeed;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        private static extern uint XInputSetState(uint userIndex, ref XInputVibration vibration);
    }
}
