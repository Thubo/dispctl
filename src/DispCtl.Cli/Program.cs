using DispCtl.Core.Backend;
using DispCtl.Core.Services;

var runner = new CommandRunner(new Win32CcdBackend());
var result = runner.Execute(args);

if (!string.IsNullOrEmpty(result.DebugLog))
{
    Console.Error.WriteLine(result.DebugLog);
}

if (!string.IsNullOrEmpty(result.Output))
{
    Console.WriteLine(result.Output);
}

if (!string.IsNullOrEmpty(result.Error))
{
    Console.Error.WriteLine(result.Error);
}

return result.ExitCode;
