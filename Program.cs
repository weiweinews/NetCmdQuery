using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NetCmdQuery
{
    internal static class Program
    {
        // 把 DPI 感知写进代码，单 exe 不依赖外部 .exe.config 也能高 DPI 清晰显示
        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [STAThread]
        private static void Main()
        {
            try
            {
                SetProcessDpiAwareness(2); // 2 = Per-Monitor DPI Aware V2 (Win10 1703+)
            }
            catch (DllNotFoundException)
            {
                // 老系统没有 shcore.dll，忽略即可
            }
            catch (EntryPointNotFoundException)
            {
                // 老系统不支持该 API，忽略即可
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Form1());
        }
    }
}
