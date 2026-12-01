using System.Diagnostics;
using System.Security;
using System.Text;

namespace changetime
{
    /// <summary>
    /// Registers the app as a Task Scheduler task that runs at logon with highest privileges.
    /// A scheduled task is used instead of the Run registry key so it can start elevated without a UAC prompt.
    /// </summary>
    public static class StartupManager
    {
        private const string TaskName = "ChangeTime Tray";

        public static bool IsEnabled() => RunSchtasks($"/Query /TN \"{TaskName}\"") == 0;

        public static void Enable()
        {
            string exe = Environment.ProcessPath!;
            string user = $"{Environment.UserDomainName}\\{Environment.UserName}";

            // XML lets us turn off the defaults that would break a tray app:
            // "don't start on battery" and the 72-hour execution limit.
            string xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo><Description>Sets the time zone and clock based on IP location.</Description></RegistrationInfo>
                  <Triggers>
                    <LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(user)}</UserId></LogonTrigger>
                  </Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{SecurityElement.Escape(user)}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Enabled>true</Enabled>
                  </Settings>
                  <Actions Context="Author">
                    <Exec><Command>{SecurityElement.Escape(exe)}</Command></Exec>
                  </Actions>
                </Task>
                """;

            string tmp = Path.Combine(Path.GetTempPath(), "changetime_task.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            try
            {
                if (RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F") != 0)
                    throw new Exception("Could not create the startup task.");
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        public static void Disable()
        {
            if (RunSchtasks($"/Delete /TN \"{TaskName}\" /F") != 0)
                throw new Exception("Could not remove the startup task.");
        }

        private static int RunSchtasks(string args)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode;
        }
    }
}
