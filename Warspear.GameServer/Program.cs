using Warspear.GameServer.Core;

var server = new Warspear.GameServer.Core.GameServer(15103);
server.OnLog += msg => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
await server.StartAsync();
Console.WriteLine("GameServer running. Press Ctrl+C or close window to stop...");
var quit = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Set(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
quit.Wait();
server.Stop();
