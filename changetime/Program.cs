namespace changetime
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            // Only allow one instance in the tray.
            using var mutex = new Mutex(true, @"Global\ChangeTime_TraySingleInstance", out bool createdNew);
            if (!createdNew) return;

            ApplicationConfiguration.Initialize();
            Application.Run(new TrayApp());
        }
    }
}
