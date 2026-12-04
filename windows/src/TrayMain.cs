// tempwatch-tray.exe: no console window, so nothing flashes at logon.
using System;
using System.Runtime.InteropServices;

namespace Tempwatch
{
    static class TrayMain
    {
        [STAThread]
        static int Main()
        {
            SetProcessDPIAware();        // a sharp icon and window on a scaled display
            return Tray.Run();
        }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    }
}
