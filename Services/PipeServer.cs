/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaMotion.Services;

/// <summary>
/// Локальный транспорт без IP-портов: именованный канал \\.\pipe\sia.motion по образцу SiaPLC-Flasher.
/// Протокол — одна строка JSON на команду, ответ — одна строка JSON; соединение обслуживает несколько команд.
/// </summary>
public sealed class PipeServer : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Func<JsonObject, CancellationToken, Task<JsonObject>>? _handler;
    private int _connections;

    public PipeServer(string pipeName)
    {
        PipeName = string.IsNullOrWhiteSpace(pipeName) ? "sia.motion" : pipeName.Trim();
    }

    public string PipeName { get; }
    public string FullName => @"\\.\pipe\" + PipeName;
    public bool IsListening { get; private set; }

    public event Action<string>? Activity;
    public event Action<int>? ConnectionsChanged;

    public void Start(Func<JsonObject, CancellationToken, Task<JsonObject>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        IsListening = true;
        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 4,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(_stop.Token);
                Interlocked.Increment(ref _connections);
                ConnectionsChanged?.Invoke(Volatile.Read(ref _connections));
                var connected = server;
                server = null;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await ServeAsync(connected);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _connections);
                        ConnectionsChanged?.Invoke(Volatile.Read(ref _connections));
                    }
                });
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Канал {FullName}: {error.Message}");
                try { await Task.Delay(200, _stop.Token); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream server)
    {
        try
        {
            using var reader = new StreamReader(server, new UTF8Encoding(false), false, 8192, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true };
            while (server.IsConnected && !_stop.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync();
                if (line is null)
                {
                    break;
                }
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                JsonObject answer;
                try
                {
                    var request = JsonNode.Parse(line) as JsonObject ?? new JsonObject();
                    string command = request["cmd"] is JsonValue value && value.TryGetValue<string>(out string? text)
                        ? text.Trim()
                        : "";
                    Activity?.Invoke(command);
                    if (_handler is null)
                    {
                        answer = new JsonObject
                        {
                            ["ok"] = false,
                            ["error"] = Localizer.Instance["pipe.error_handler_not_ready"],
                        };
                    }
                    else
                    {
                        var result = await _handler(request, _stop.Token);
                        answer = result ?? new JsonObject
                        {
                            ["ok"] = false,
                            ["error"] = Localizer.Instance["pipe.error_empty_response"],
                        };
                    }
                }
                catch (Exception error)
                {
                    answer = new JsonObject
                    {
                        ["ok"] = false,
                        ["error"] = Localizer.Instance.Format("pipe.error_command_fmt", error.Message),
                    };
                }

                await writer.WriteLineAsync(answer.ToJsonString());
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // клиент мог отключиться раньше ответа — это штатное завершение сеанса
        }
        finally
        {
            try { server.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        IsListening = false;
        try { _stop.Cancel(); } catch { }
        try { _stop.Dispose(); } catch { }
    }
}
