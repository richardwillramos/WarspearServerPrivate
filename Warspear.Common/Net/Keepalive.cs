using System.Buffers.Binary;
using Warspear.Common.Protocol;

namespace Warspear.Common.Net;

/// <summary>
/// Keepalive / heartbeat do servidor (notebook §2.10).
///
/// Observado no oficial (MITM indexado, 2770.8s, 0 frames ruins):
///
///   * `id=5` (S->C, 4B, sempre `00000000`) a cada ~1.000s — o cliente
///     responde `id=3` (4B, `00000000`) em ~22ms. Par **1:1** (2715 = 2715).
///   * `id=16` (S->C, 2B, u16 LE que incrementa 1 por frame) a cada
///     **~8.2s** (deltas 6.2..9.2s; pares `(16,16)` x241).
///   * `id=85`/`id=86` (S->C, **size 0**) no mesmo ciclo de 8.2s.
///
/// O oficial nunca fica mudo: silencio S->C mediana 0.08s, max 6.17s.
/// Nosso servidor, apos o replay, nao manda nada -> o cliente derruba em
/// ~17..31s (136 sessoes no log).
///
/// `id=4` NAO entra aqui: ele e **resposta** a C->S `id=2` (93.2% dos
/// `id=4` tem um `id=2` antes, latencia mediana 101ms) — ver handler.
///
/// Port fiel de wsserver/net/keepalive.py.
/// </summary>
public static class Keepalive
{
    public const double TickFast = 1.0;      // id=5 (cadencia oficial mediana 1.000s)
    public const double TickSlow = 8.2;      // id=16 + par 85/86 (cadencia oficial ~8.2s)

    // Contador de ms usado no id=4. A base reproduz a ordem de grandeza
    // observada no oficial (0x658c01b8 = 1703674296 ms ~ 19.7 dias de
    // uptime); a partir dai e monotono com o relogio da nossa maquina.
    private const uint BaseMs = 1703674296;
    private static readonly double T0 = TimeSpan.FromTicks(DateTime.UtcNow.Ticks).TotalSeconds;

    private static readonly byte[] Heartbeat = Wire.Frame(5, new byte[4]);   // id=5, payload constante
    private static readonly byte[] Ping85 = Wire.Frame(85, Array.Empty<byte>());                    // id=85, size 0
    private static readonly byte[] Ping86 = Wire.Frame(86, Array.Empty<byte>());                    // id=86, size 0

    public static uint ServerMs()
    {
        double elapsed = (TimeSpan.FromTicks(DateTime.UtcNow.Ticks).TotalSeconds - T0) * 1000;
        return (BaseMs + (uint)elapsed) & 0xFFFFFFFF;
    }

    public static byte[] TimeReply()
    {
        var payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, ServerMs());
        return Wire.Frame(4, payload);
    }

    public static async Task RunAsync(Func<byte[], ValueTask> write, CancellationToken ct)
    {
        double nextFast = 0;
        double nextSlow = 0;
        ushort seq16 = 0;
        var now = TimeSpan.FromTicks(DateTime.UtcNow.Ticks).TotalSeconds;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                now = TimeSpan.FromTicks(DateTime.UtcNow.Ticks).TotalSeconds;

                if (now >= nextFast)
                {
                    await write(Heartbeat);
                    nextFast = Math.Max(nextFast + TickFast, now + TickFast);
                }

                if (now >= nextSlow)
                {
                    seq16 = (ushort)(seq16 + 1);
                    var frame16 = Wire.Frame(16, Wire.GetBytesUInt16(seq16));
                    await write(frame16);
                    await write(Ping85);
                    await write(Ping86);
                    nextSlow = Math.Max(nextSlow + TickSlow, now + TickSlow);
                }

                double wait = Math.Min(nextFast, nextSlow) - now;
                if (wait > 0)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(wait, 0.001)), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // normal
        }
    }
}