using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CrewChiefV4
{
    public partial class MainWindow
    {
        private const int RadioModeHotkeyId = 0x5243;
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // CTRL + SHIFT + F10, once per press; scoped to this application's window lifetime.
            if (!RegisterHotKey(Handle, RadioModeHotkeyId, 0x4000 | 0x0002 | 0x0004, (uint)Keys.F10))
                Console.WriteLine("[KI-Team] Strg+Umschalt+F10 ist bereits belegt. Funkmodus weiterhin im Cockpit oder per Controller-Aktion wechseln.");
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotKey(Handle, RadioModeHotkeyId);
            base.OnHandleDestroyed(e);
        }
    }
}
