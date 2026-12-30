using System;
using System.Net.WebSockets;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DamageMeter;

internal sealed class OverlayFeed : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private int _port;

    public volatile CombatSession? Latest;
    public volatile string Status = "대기 중";

    public void Configure(bool enabled, int port)
    {
        int next = enabled ? Math.Clamp(port, 1, 65535) : 0;
        if (next == _port) return;
        lock (_gate)
        {
            _cts?.Cancel();
            _cts = null;
            _port = next;
            Latest = null;
            Status = enabled ? "연결 중" : "꺼짐";
            if (!enabled) return;
            var source = new CancellationTokenSource();
            _cts = source;
            _ = Task.Run(async () =>
            {
                try { await RunAsync(next, source.Token); }
                catch (Exception) when (source.IsCancellationRequested) { }
                finally { lock (_gate) source.Dispose(); }
            });
        }
    }

    private void Publish(CancellationToken ct, string status, CombatSession? data = null)
    {
        lock (_gate)
        {
            if (ct.IsCancellationRequested) return;
            Latest = data;
            Status = status;
        }
    }

    private async Task RunAsync(int port, CancellationToken ct)
    {
        var buffer = new byte[65536];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.Proxy = null;
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                ws.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), ct);
                string player = "";
                Publish(ct, "연결됨 · 전투 대기");

                var sub = JsonSerializer.SerializeToUtf8Bytes(new { call = "subscribe", events = new[] { "CombatData", "ChangePrimaryPlayer" } });
                await ws.SendAsync(sub.AsMemory(), WebSocketMessageType.Text, true, ct);

                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    bool complete = false;
                    while (!complete)
                    {
                        var result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
                        if (result.MessageType != WebSocketMessageType.Text) throw new IOException();
                        ms.Write(buffer, 0, result.Count);
                        complete = result.EndOfMessage;
                        if (ms.Length > 4 * 1024 * 1024) throw new Exception("Frame too large");
                    }
                    ms.Position = 0;
                    using var doc = JsonDocument.Parse(ms);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("type", out var ev)) continue;
                    if (ev.GetString() == "ChangePrimaryPlayer" && root.TryGetProperty("charName", out var name))
                        player = name.GetString() ?? "";
                    if (ev.GetString() == "CombatData")
                    {
                        var session = OverlayParser.Parse(root, player);
                        Publish(ct, session == null ? "연결됨 · 전투 대기" : "연결됨", session);
                    }
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            Publish(ct, "연결 끊김 · 재시도 중");
            await Task.Delay(3000, ct);
        }
    }

    public void Dispose() => Configure(false, 0);
}
