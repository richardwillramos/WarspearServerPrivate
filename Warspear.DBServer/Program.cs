using Warspear.DBServer.Core;

var server = new DatabaseServer(8050);
server.OnLog += msg => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
await server.StartAsync();
Console.WriteLine("DBServer running. Press Ctrl+C or close window to stop...");
var quit = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Set(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
quit.Wait();
server.Stop();
