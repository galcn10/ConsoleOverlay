using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Playnite.SDK;

namespace ConsoleOverlay
{
    // El mando como ratón, solo mientras el navegador de la ayuda de logros está delante:
    //   stick izquierdo  -> mueve el puntero (más rápido cuanto más tiempo o más inclinado)
    //   A                -> clic (mantener = arrastrar)
    //   stick derecho arriba/abajo o cruceta arriba/abajo -> desplazar la página
    //   LB / RB (y cruceta izquierda/derecha)             -> atrás / adelante
    // Las direcciones llegan como pulsaciones desde Playnite (sirve cualquier mando); si además el mando es XInput, se usa la
    // inclinación real del stick para un movimiento más fino.
    internal static class PadMouse
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly object gate = new object();
        private static Thread thread;
        private static volatile bool running;
        private static volatile bool left, right, up, down, scrollUp, scrollDown, clickDown;

        public static bool Active
        {
            get { return running; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XState
        {
            public uint PacketNumber;
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short LX, LY, RX, RY;
        }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern int XGet14(int index, out XState state);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern int XGet91(int index, out XState state);

        private const uint MouseLeftDown = 0x0002, MouseLeftUp = 0x0004, MouseWheel = 0x0800;
        private static int xinputMode; // 0 = xinput1_4, 1 = xinput9_1_0, 2 = no disponible

        public static void Start()
        {
            lock (gate)
            {
                if (running)
                {
                    return;
                }
                left = right = up = down = scrollUp = scrollDown = clickDown = false;
                running = true;
                thread = new Thread(Loop) { IsBackground = true, Name = "pad-mouse" };
                thread.Start();
            }
            try
            {
                // El puntero empieza en el centro de la pantalla, a la vista.
                SetCursorPos(GetSystemMetrics(0) / 2, GetSystemMetrics(1) / 2);
            }
            catch
            {
            }
            logger.Info("Mando como ratón: activado.");
        }

        // Mueve el puntero un píxel y lo devuelve: un movimiento real de ratón despierta a la ventana que tiene debajo
        // (por si el navegador se quedó sin pintar mientras estaba tapado).
        public static void Nudge()
        {
            try
            {
                POINT p;
                if (GetCursorPos(out p))
                {
                    SetCursorPos(p.X + 1, p.Y);
                    Thread.Sleep(15);
                    SetCursorPos(p.X, p.Y);
                }
            }
            catch
            {
            }
        }

        public static void Stop()
        {
            lock (gate)
            {
                if (!running)
                {
                    return;
                }
                running = false;
            }
            try
            {
                if (clickDown)
                {
                    clickDown = false;
                    mouse_event(MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
                }
            }
            catch
            {
            }
            logger.Info("Mando como ratón: desactivado.");
        }

        // Devuelve true si el botón lo ha usado el ratón (el menú no debe hacer nada con él).
        public static bool Button(string name, bool pressed)
        {
            if (!running)
            {
                return false;
            }
            try
            {
                switch (name)
                {
                    case "LeftStickLeft": left = pressed; return true;
                    case "LeftStickRight": right = pressed; return true;
                    case "LeftStickUp": up = pressed; return true;
                    case "LeftStickDown": down = pressed; return true;
                    case "RightStickUp":
                    case "DPadUp":
                        scrollUp = pressed;
                        return true;
                    case "RightStickDown":
                    case "DPadDown":
                        scrollDown = pressed;
                        return true;
                    case "A":
                        if (pressed != clickDown)
                        {
                            clickDown = pressed;
                            mouse_event(pressed ? MouseLeftDown : MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
                        }
                        return true;
                    case "LeftShoulder":
                    case "DPadLeft":
                        if (pressed)
                        {
                            AltArrow(0x25);
                        }
                        return true;
                    case "RightShoulder":
                    case "DPadRight":
                        if (pressed)
                        {
                            AltArrow(0x27);
                        }
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        // Alt + flecha: atrás / adelante en cualquier navegador.
        private static void AltArrow(byte arrow)
        {
            NativeMethods.keybd_event(0x12, 0, 0, UIntPtr.Zero);
            NativeMethods.keybd_event(arrow, 0, 1, UIntPtr.Zero);
            NativeMethods.keybd_event(arrow, 0, 1 | 2, UIntPtr.Zero);
            NativeMethods.keybd_event(0x12, 0, 2, UIntPtr.Zero);
        }

        // Inclinación de los sticks del primer mando XInput conectado (-1..1). False si no hay ninguno.
        private static bool ReadSticks(out double lx, out double ly, out double ry)
        {
            lx = ly = ry = 0;
            if (xinputMode == 2)
            {
                return false;
            }
            for (int i = 0; i < 4; i++)
            {
                XState st;
                int rc;
                try
                {
                    rc = xinputMode == 0 ? XGet14(i, out st) : XGet91(i, out st);
                }
                catch (DllNotFoundException)
                {
                    xinputMode++;
                    return false;
                }
                catch (EntryPointNotFoundException)
                {
                    xinputMode++;
                    return false;
                }
                if (rc == 0)
                {
                    lx = st.LX / 32767.0;
                    ly = st.LY / 32767.0;
                    ry = st.RY / 32767.0;
                    return true;
                }
            }
            return false;
        }

        private static double Curve(double v, double dead)
        {
            double a = Math.Abs(v);
            if (a < dead)
            {
                return 0;
            }
            double k = Math.Min(1.0, (a - dead) / (1.0 - dead));
            return Math.Sign(v) * k * k; // cuadrática: precisión cerca del centro, velocidad al fondo
        }

        private static void Loop()
        {
            Stopwatch clock = Stopwatch.StartNew();
            double last = 0;
            double fx = 0, fy = 0;      // fracciones de píxel pendientes
            double held = 0;            // segundos con una dirección pulsada (acelera el puntero)
            double wheelDue = 0;        // desplazamiento acumulado, en «muescas» de rueda
            bool seeded = false;
            try
            {
                int sw = Math.Max(1, GetSystemMetrics(0)), sh = Math.Max(1, GetSystemMetrics(1));
                double maxSpeed = sh * 1.15;   // píxeles por segundo al máximo: cruza la pantalla en algo menos de un segundo
                while (running)
                {
                    Thread.Sleep(8);
                    double now = clock.Elapsed.TotalSeconds;
                    double dt = Math.Min(0.05, now - last);
                    last = now;

                    double ax = 0, ay = 0, ws = 0;
                    double lx, ly, ry;
                    bool analog = ReadSticks(out lx, out ly, out ry);
                    if (analog)
                    {
                        ax = Curve(lx, 0.22);
                        ay = -Curve(ly, 0.22);
                        ws = Curve(ry, 0.30);
                    }
                    if (ax == 0 && ay == 0)
                    {
                        // Sin stick analógico (o en reposo): direcciones como botones, con aceleración mientras se mantienen.
                        double dx = (right ? 1 : 0) - (left ? 1 : 0);
                        double dy = (down ? 1 : 0) - (up ? 1 : 0);
                        if (dx != 0 || dy != 0)
                        {
                            held += dt;
                            double k = 0.18 + 0.82 * Math.Min(1.0, held / 0.7);
                            double len = Math.Sqrt(dx * dx + dy * dy);
                            ax = dx / len * k;
                            ay = dy / len * k;
                        }
                        else
                        {
                            held = 0;
                        }
                    }
                    if (ax != 0 || ay != 0)
                    {
                        POINT p;
                        if (GetCursorPos(out p))
                        {
                            if (!seeded)
                            {
                                fx = 0;
                                fy = 0;
                                seeded = true;
                            }
                            fx += ax * maxSpeed * dt;
                            fy += ay * maxSpeed * dt;
                            int mx = (int)fx, my = (int)fy;
                            if (mx != 0 || my != 0)
                            {
                                fx -= mx;
                                fy -= my;
                                SetCursorPos(Math.Max(0, Math.Min(sw - 1, p.X + mx)), Math.Max(0, Math.Min(sh - 1, p.Y + my)));
                            }
                        }
                    }
                    else
                    {
                        seeded = false;
                    }

                    if (ws == 0)
                    {
                        ws = (scrollUp ? 1 : 0) - (scrollDown ? 1 : 0);
                    }
                    if (ws != 0)
                    {
                        wheelDue += ws * 9.0 * dt; // hasta 9 muescas por segundo
                        int notches = (int)(wheelDue * 4); // en cuartos de muesca, para que sea suave
                        if (notches != 0)
                        {
                            wheelDue -= notches / 4.0;
                            mouse_event(MouseWheel, 0, 0, notches * 30, UIntPtr.Zero);
                        }
                    }
                    else
                    {
                        wheelDue = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Mando como ratón: error");
                running = false;
            }
        }
    }
}
