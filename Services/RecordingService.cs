/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Timers;
using SiaMotion.Webp;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>
/// Запись окна в анимированный WebP: System.Timers.Timer с частотой FPS, первый кадр сразу,
/// автосохранение отдельным таймером. Все кадры идут через WebpFrameWriter.
/// </summary>
internal sealed class RecordingService : IDisposable
{
    private readonly object _gate = new();
    private readonly ClientAreaCapture _capture;
    private readonly WindowEnumerator _windows;

    private System.Timers.Timer? _frameTimer;
    private System.Timers.Timer? _autoSaveTimer;
    private FileStream? _stream;
    private WebpFrameWriter? _writer;
    private IntPtr _handle;
    private int _fps = 15;
    private int _targetWidth;
    private int _targetHeight;
    private TimeSpan _frameDelay;
    private int _frames;
    private int _misses;
    private int _busy;
    private DateTime _startedAt;
    private DateTime _lastFrameAt;
    private TimeSpan _elapsed;
    private bool _recording;
    private bool _processing;
    private string _outputPath = string.Empty;
    private string _recordPath = string.Empty;
    private string _finalPath = string.Empty;
    private WebpOptimizeOptions? _optimize;
    private string? _error;
    private string _message = "готов";
    private RecorderSnapshot _snapshot = RecorderSnapshot.Idle();

    public RecordingService(ClientAreaCapture capture, WindowEnumerator windows)
    {
        _capture = capture;
        _windows = windows;
    }

    public event EventHandler<RecorderSnapshot>? StateChanged;

    public bool IsRecording
    {
        get
        {
            lock (_gate)
            {
                return _recording;
            }
        }
    }

    public bool IsProcessing
    {
        get
        {
            lock (_gate)
            {
                return _processing;
            }
        }
    }

    public RecorderSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public void Start(WindowTarget target, RecorderOptions options, string outputPath)
    {
        if (options.Fps is < 1 or > 30)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "FPS должен быть от 1 до 30.");
        }

        if (options.AutoSaveSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Автосохранение не может быть отрицательным.");
        }

        if (options.Quality is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Качество WebP должно быть от 1 до 100.");
        }

        if (!_windows.EnsureVisible(target.Handle))
        {
            throw new InvalidOperationException("Окно уже закрыто.");
        }

        if (!_windows.TryGetClientSize(target.Handle, out var sourceWidth, out var sourceHeight))
        {
            throw new InvalidOperationException("У окна нет клиентской области. Разверните его и попробуйте снова.");
        }

        var width = options.Width;
        var height = options.Height;
        if (width <= 0 && height <= 0)
        {
            width = sourceWidth;
            height = sourceHeight;
        }
        else if (width <= 0)
        {
            if (options.NoUpscale && height >= sourceHeight)
            {
                width = sourceWidth;
                height = sourceHeight;
            }
            else
            {
                width = Math.Max(1, (int)Math.Round(sourceWidth * (height / (double)sourceHeight)));
            }
        }
        else if (height <= 0)
        {
            if (options.NoUpscale && width >= sourceWidth)
            {
                width = sourceWidth;
                height = sourceHeight;
            }
            else
            {
                height = Math.Max(1, (int)Math.Round(sourceHeight * (width / (double)sourceWidth)));
            }
        }
        else if (options.NoUpscale)
        {
            // Пресеты сайта задают рамку максимального размера и никогда не растягивают
            // меньшее окно и не меняют его пропорции: источник крупнее — вписываем, иначе 1:1.
            var scale = Math.Min(1.0, Math.Min(width / (double)sourceWidth, height / (double)sourceHeight));
            width = Math.Max(1, (int)Math.Round(sourceWidth * scale));
            height = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        }

        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("Нулевой размер кадра.");
        }

        if ((long)width * height > 16 * 1024 * 1024)
        {
            throw new InvalidOperationException("Размер кадра больше 16 мегапикселей.");
        }

        lock (_gate)
        {
            if (_recording)
            {
                throw new InvalidOperationException("Запись уже идёт.");
            }

            if (_processing)
            {
                throw new InvalidOperationException("Идёт обработка предыдущего WebP, подождите.");
            }

            var folder = Path.GetDirectoryName(outputPath) ?? AppConfig.BaseDirectory;
            Directory.CreateDirectory(folder);
            _finalPath = outputPath;
            _optimize = options.OptimizeAfter ? options.Optimize : null;
            _recordPath = _optimize is null
                ? outputPath
                : Path.Combine(folder, Path.GetFileNameWithoutExtension(outputPath) + ".raw.webp");
            _stream = new FileStream(_recordPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            // Для пресетной обработки сохраняем промежуточный поток без потерь,
            // чтобы итоговый WebP кодировался из точных кадров. Без обработки пишем сжатый сразу.
            _writer = new WebpFrameWriter(
                _stream,
                width,
                height,
                options.LoopCount,
                lossless: _optimize is not null,
                quality: options.Quality);
            _handle = target.Handle;
            _fps = options.Fps;
            _targetWidth = width;
            _targetHeight = height;
            _frameDelay = TimeSpan.FromSeconds(1.0 / options.Fps);
            _frames = 0;
            _misses = 0;
            _startedAt = DateTime.UtcNow;
            _elapsed = TimeSpan.Zero;
            _outputPath = outputPath;
            _error = null;
            _message = "запись начата";
            _processing = false;
            _recording = true;

            if (!_capture.TryCapture(_handle, _targetWidth, _targetHeight, out var first, out var error) || first is null)
            {
                _recording = false;
                _writer.Dispose();
                _writer = null;
                _stream.Dispose();
                _stream = null;
                _error = error;
                _message = "первый кадр не получен";
                _snapshot = BuildSnapshot();
                try
                {
                    if (File.Exists(_recordPath)) File.Delete(_recordPath);
                }
                catch
                {
                    // Пустой файл не критичен.
                }

                throw new InvalidOperationException("Первый кадр не получен: " + error);
            }

            // Точка отсчёта — момент получения кадра, а не окончания его сжатия.
            // Кодирование WebP занимает время; если сдвигать метку после AddFrame,
            // следующая задержка окажется меньше реальной и анимация ускорится.
            var firstCapturedAt = DateTime.UtcNow;
            _writer.AddFrame(first.Pixels, first.Stride, _frameDelay);
            _frames = 1;
            _lastFrameAt = firstCapturedAt;
            _snapshot = BuildSnapshot();
        }

        _frameTimer = new System.Timers.Timer(1000.0 / options.Fps)
        {
            AutoReset = true,
            Enabled = true,
        };
        _frameTimer.Elapsed += OnFrame;

        if (options.AutoSaveSeconds > 0)
        {
            _autoSaveTimer = new System.Timers.Timer(options.AutoSaveSeconds * 1000.0)
            {
                AutoReset = false,
                Enabled = true,
            };
            _autoSaveTimer.Elapsed += OnAutoSave;
        }

        Log.Write("запись: " + target.Title + " → " + outputPath + ", " + width + "×" + height + ", " + options.Fps + " FPS" +
                  (options.AutoSaveSeconds > 0 ? ", автосохранение " + options.AutoSaveSeconds + " с" : ", без автосохранения"));
        Raise(_snapshot);
    }

    public string StopAndSave(string reason, string? error = null)
    {
        RecorderSnapshot snapshot;
        string? optimizeSource = null;
        string finalPath = string.Empty;
        WebpOptimizeOptions? optimize = null;

        lock (_gate)
        {
            if (!_recording && _writer is null)
            {
                return _outputPath;
            }

            _recording = false;
            _frameTimer?.Stop();
            _frameTimer?.Dispose();
            _frameTimer = null;
            _autoSaveTimer?.Stop();
            _autoSaveTimer?.Dispose();
            _autoSaveTimer = null;

            if (_elapsed == TimeSpan.Zero)
            {
                _elapsed = DateTime.UtcNow - _startedAt;
            }

            try
            {
                _writer?.Complete();
            }
            catch (Exception exception)
            {
                _error = exception.Message;
                Log.Error("WebP не завершён", exception);
            }

            _writer?.Dispose();
            _writer = null;
            _stream?.Dispose();
            _stream = null;

            if (_frames == 0)
            {
                try
                {
                    if (File.Exists(_recordPath)) File.Delete(_recordPath);
                }
                catch
                {
                    // Пустой файл не критичен.
                }

                _outputPath = string.Empty;
                _processing = false;
            }
            else if (_optimize is not null)
            {
                _processing = true;
                _outputPath = _finalPath;
                optimizeSource = _recordPath;
                finalPath = _finalPath;
                optimize = _optimize;
                _message = "обработка WebP";
            }
            else
            {
                _processing = false;
                _outputPath = _finalPath;
                _message = reason;
            }

            if (!string.IsNullOrWhiteSpace(error))
            {
                _error = error;
            }

            if (!_processing)
            {
                _message = reason;
            }

            snapshot = BuildSnapshot();
            _snapshot = snapshot;
        }

        Log.Write("запись остановлена: " + reason + ", кадров " + snapshot.Frames +
                  (string.IsNullOrWhiteSpace(snapshot.OutputPath) ? string.Empty : ", файл " + snapshot.OutputPath) +
                  (string.IsNullOrWhiteSpace(snapshot.Error) ? string.Empty : ", ошибка " + snapshot.Error) +
                  (snapshot.IsProcessing ? ", идёт обработка" : string.Empty));
        Raise(snapshot);

        if (optimizeSource is not null && optimize is not null)
        {
            _ = Task.Run(() => OptimizeInBackground(optimizeSource, finalPath, optimize));
        }

        return snapshot.OutputPath;
    }

    private void OptimizeInBackground(string source, string finalPath, WebpOptimizeOptions options)
    {
        RecorderSnapshot snapshot;
        try
        {
            var result = WebpOptimizer.Optimize(source, finalPath, options, Log.Write);
            try
            {
                if (File.Exists(source)) File.Delete(source);
            }
            catch
            {
                // Исходник можно оставить, если файл занят.
            }

            lock (_gate)
            {
                _processing = false;
                _frames = result.Frames;
                _targetWidth = result.Width;
                _targetHeight = result.Height;
                _elapsed = result.Duration;
                _outputPath = finalPath;
                _error = null;
                _message = "готово";
                _snapshot = BuildSnapshot();
                snapshot = _snapshot;
            }
        }
        catch (Exception exception)
        {
            Log.Error("обработка WebP", exception);
            lock (_gate)
            {
                _processing = false;
                _outputPath = source;
                _error = exception.Message;
                _message = "ошибка обработки";
                _snapshot = BuildSnapshot();
                snapshot = _snapshot;
            }
        }

        Raise(snapshot);
    }

    public void Dispose()
    {
        try
        {
            if (IsRecording)
            {
                StopAndSave("выход");
            }
        }
        catch (Exception exception)
        {
            Log.Error("остановка при выходе", exception);
        }
    }

    private void OnFrame(object? sender, ElapsedEventArgs e)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            return;
        }

        try
        {
            var fatal = false;
            var error = string.Empty;
            var frames = 0;

            lock (_gate)
            {
                if (!_recording || _writer is null)
                {
                    return;
                }

                if (!_capture.TryCapture(_handle, _targetWidth, _targetHeight, out var frame, out error) || frame is null)
                {
                    _misses++;
                    if (_misses >= 5)
                    {
                        fatal = true;
                    }
                }
                else
                {
                    // Показываем кадр столько, сколько реально прошло с прошлого
                    // успешного кадра: при пропуске тактов анимация WebP не ускоряется.
                    // Время получаем сразу после захвата. Оно не должно зависеть от того,
                    // сколько заняло кодирование предыдущего или текущего кадра WebP.
                    var capturedAt = DateTime.UtcNow;
                    var delay = _frames == 0 ? _frameDelay : capturedAt - _lastFrameAt;
                    if (delay < TimeSpan.FromMilliseconds(10))
                    {
                        delay = TimeSpan.FromMilliseconds(10);
                    }

                    // Длительность кадра — реальный интервал между моментами захвата.
                    // Метку двигаем до AddFrame: иначе медленное сжатие «съедает» время
                    // и при воспроизведении запись ускоряется.
                    _lastFrameAt = capturedAt;
                    _writer.AddFrame(frame.Pixels, frame.Stride, delay);
                    _frames++;
                    _misses = 0;
                }

                frames = _frames;
            }

            if (fatal)
            {
                StopAndSave("окно недоступно", error);
                return;
            }

            if (frames % Math.Max(1, _fps) == 0)
            {
                lock (_gate)
                {
                    _snapshot = BuildSnapshot();
                }

                Raise(_snapshot);
            }
        }
        catch (Exception exception)
        {
            Log.Error("кадр WebP", exception);
            StopAndSave("ошибка записи", exception.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void OnAutoSave(object? sender, ElapsedEventArgs e) =>
        StopAndSave("автосохранение по таймеру");

    private RecorderSnapshot BuildSnapshot()
    {
        var elapsed = _recording ? DateTime.UtcNow - _startedAt : _elapsed;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        return new RecorderSnapshot(
            _recording,
            _processing,
            _frames,
            elapsed,
            _targetWidth,
            _targetHeight,
            _outputPath,
            _error,
            _message);
    }

    private void Raise(RecorderSnapshot snapshot) =>
        StateChanged?.Invoke(this, snapshot);
}
