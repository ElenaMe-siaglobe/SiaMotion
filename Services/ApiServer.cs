/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;

namespace SiaMotion.Services;

/// <summary>Локальный API на loopback: состояние, показ окна и настроек, старт и стоп записи.</summary>
internal sealed class ApiServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly MainWindow _window;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly int _port;
    private readonly string _token;
    private bool _started;

    public ApiServer(MainWindow window, int port)
    {
        _window = window;
        _port = port;
        _token = ApiToken.Ensure();
    }

    public void Start()
    {
        if (_started) return;

        try
        {
            _listener.Prefixes.Add($"http://{IPAddress.Loopback}:{_port}/");
            _listener.Start();
            _started = true;
            _ = Task.Run(ListenLoopAsync);
            Log.Write("API: http://127.0.0.1:" + _port + "/");
        }
        catch (Exception exception)
        {
            Log.Error("API не поднялся на порту " + _port, exception);
        }
    }

    public void Dispose()
    {
        if (!_started)
        {
            _cancellation.Dispose();
            return;
        }

        try
        {
            _cancellation.Cancel();
            _listener.Stop();
            _listener.Close();
        }
        catch
        {
            // Останавливаемся молча.
        }

        _cancellation.Dispose();
        _started = false;
        Log.Write("API остановлен");
    }

    private async Task ListenLoopAsync()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException) when (_cancellation.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception exception)
            {
                Log.Error("API: приём запроса", exception);
                break;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        var method = request.HttpMethod.ToUpperInvariant();
        var path = NormalizePath(request.Url?.AbsolutePath);

        try
        {
            if (method == "GET" && path == "/api/health")
            {
                await WriteJsonAsync(response, 200, new { ok = true, app = AppConfig.ProgramId });
                return;
            }

            if (method == "GET" && path == "/api/version")
            {
                await WriteJsonAsync(response, 200, new
                {
                    ok = true,
                    app = AppConfig.ProgramId,
                    version = AppConfig.Version,
                    mode = AppConfig.Build,
                });
                return;
            }

            if (method == "GET" && path == "/api/state")
            {
                var state = await Dispatcher.UIThread.InvokeAsync(() => _window.ApiState());
                await WriteJsonAsync(response, 200, state);
                return;
            }

            if (method == "GET" && (path == "/api/windows" || path == "/api/state/windows"))
            {
                var windows = await Dispatcher.UIThread.InvokeAsync(() =>
                    _window.ApiWindows().Select(window => new { title = window.Title, width = window.Width, height = window.Height }).ToArray());
                await WriteJsonAsync(response, 200, new { ok = true, windows });
                return;
            }

            if (!HasToken(request))
            {
                await WriteJsonAsync(response, 401, new { ok = false, error = "нет локального токена" });
                return;
            }

            if (method == "POST" && path == "/api/window")
            {
                await Dispatcher.UIThread.InvokeAsync(_window.ShowMainWindow);
                await WriteJsonAsync(response, 200, new { ok = true });
                return;
            }

            if (method == "POST" && path == "/api/settings")
            {
                await Dispatcher.UIThread.InvokeAsync(_window.ShowSettings);
                await WriteJsonAsync(response, 200, new { ok = true, settingsOpen = _window.IsSettingsOpen });
                return;
            }

            if (method == "POST" && path == "/api/record/start")
            {
                var body = await ReadBodyAsync(request);
                var title = ReadTitle(body);
                var autoConvert = ReadBoolOption(body, "autoConvertMp4", "autoConvert", "convertMp4", "auto_convert_mp4");
                var audioPath = ReadStringOption(body, "audioPath", "audio", "mp3", "audio_path");
                var result = await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _window.StartRecording(title, autoConvert, audioPath);
                    return _window.ApiErrorText;
                });
                var state = await Dispatcher.UIThread.InvokeAsync(() => _window.ApiState());
                await WriteJsonAsync(response, string.IsNullOrWhiteSpace(result) ? 200 : 400, state);
                return;
            }

            if (method == "POST" && path == "/api/record/stop")
            {
                await Dispatcher.UIThread.InvokeAsync(() => _window.StopRecording());
                var state = await Dispatcher.UIThread.InvokeAsync(() => _window.ApiState());
                await WriteJsonAsync(response, 200, state);
                return;
            }

            if (method == "POST" && (path == "/api/convert" || path == "/api/mp4" || path == "/api/mp4/convert"))
            {
                var body = await ReadBodyAsync(request);
                var input = ReadStringOption(body, "input", "inputWebp", "input_webp", "webp", "file", "path") ?? string.Empty;
                var audioPath = ReadStringOption(body, "audioPath", "audio", "audio_path", "mp3");
                var outputPath = ReadStringOption(body, "out", "output", "outputPath", "output_path");
                var fps = ReadIntOption(body, "fps") ?? Mp4Converter.DefaultFps;
                var result = await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var output = _window.StartManualConversion(input, audioPath, outputPath, fps);
                    return new { output, error = _window.ApiErrorText };
                });
                var state = await Dispatcher.UIThread.InvokeAsync(() => _window.ApiState());
                await WriteJsonAsync(response, string.IsNullOrWhiteSpace(result.error) ? 200 : 400, state);
                return;
            }

            await WriteJsonAsync(response, 404, new { ok = false, error = "неизвестный метод" });
        }
        catch (Exception exception)
        {
            Log.Error("API " + method + " " + path, exception);
            try
            {
                await WriteJsonAsync(response, 500, new { ok = false, error = exception.Message });
            }
            catch
            {
                // Ответ уже мог уйти.
            }
        }
    }

    private bool HasToken(HttpListenerRequest request)
    {
        var header = request.Headers["X-Sia-Token"];
        var query = request.QueryString["token"];
        var candidate = string.IsNullOrEmpty(header) ? query : header;
        return string.Equals(candidate, _token, StringComparison.Ordinal);
    }

    private static string? ReadTitle(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("windowTitle", out var title)
                ? title.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadStringOption(string json, params string[] names)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var name in names)
            {
                if (!document.RootElement.TryGetProperty(name, out var value)) continue;
                if (value.ValueKind == JsonValueKind.String) return (value.GetString() ?? string.Empty).Trim();
                if (value.ValueKind == JsonValueKind.Null) return string.Empty;
            }
        }
        catch
        {
            // Некорректный JSON обработается как отсутствие параметра.
        }
        return null;
    }

    private static bool? ReadBoolOption(string json, params string[] names)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var name in names)
            {
                if (!document.RootElement.TryGetProperty(name, out var value)) continue;
                if (value.ValueKind == JsonValueKind.True) return true;
                if (value.ValueKind == JsonValueKind.False) return false;
                if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out bool parsed)) return parsed;
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)) return number != 0;
            }
        }
        catch
        {
            // Некорректный JSON — параметр не задан.
        }
        return null;
    }

    private static int? ReadIntOption(string json, string name)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty(name, out var value) &&
                value.TryGetInt32(out int parsed))
            {
                return parsed;
            }
        }
        catch
        {
            // Некорректный JSON — параметр не задан.
        }
        return null;
    }

    private static async Task<string> ReadBodyAsync(HttpListenerRequest request)
    {
        if (!request.HasEntityBody) return string.Empty;
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, int status, object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.OutputStream.Close();
    }

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "/";
        var normalized = path.Trim().ToLowerInvariant();
        return normalized.Length > 1 ? normalized.TrimEnd('/') : normalized;
    }
}
