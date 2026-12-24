/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Diagnostics;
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
    private RawFrameSpool? _rawSpool;
    private bool _useRawSpool;
    private CancellationTokenSource? _rawCaptureCancel;
    private IntPtr _handle;
    private int _fps = 15;
    private int _targetWidth;
    private int _targetHeight;
    private TimeSpan _frameDelay;
    private int _frames;
    private int _misses;
    private int _busy;
    private double _captureMs;
    private double _encodeMs;
    private DateTime _startedAt;
    private DateTime _lastFrameAt;
    private TimeSpan _elapsed;
    private bool _recording;
    private bool _processing;
    private string _outputPath = string.Empty;
    private string _recordPath = string.Empty;
    private string _finalPath = string.Empty;
    private WebpOptimizeOptions? _optimize;
    private bool _autoConvertMp4;
    private string _audioPath = string.Empty;
    private string _mp4Path = string.Empty;
    private int _mp4Percent;
    private bool _isConvertingMp4;
    private int _quality = 96;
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

        if (options.AutoConvertMp4 && !string.IsNullOrWhiteSpace(options.AudioPath))
        {
            var audio = Path.GetFullPath(options.AudioPath);
            if (!File.Exists(audio)) throw new FileNotFoundException("Нет файла озвучки MP3.", audio);
            if (!string.Equals(Path.GetExtension(audio), ".mp3", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Озвучка должна быть в формате .mp3.");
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
            _useRawSpool = options.RawSpool;
            _quality = options.Quality;
            _optimize = options.OptimizeAfter ? options.Optimize : null;
            _autoConvertMp4 = options.AutoConvertMp4;
            _audioPath = string.IsNullOrWhiteSpace(options.AudioPath) ? string.Empty : Path.GetFullPath(options.AudioPath);
            _mp4Path = string.Empty;
            _mp4Percent = 0;
            _isConvertingMp4 = false;
            var stem = Path.GetFileNameWithoutExtension(outputPath);
            _recordPath = _useRawSpool
                ? Path.Combine(folder, stem + ".rawframes")
                : (_optimize is null ? outputPath : Path.Combine(folder, stem + ".raw.webp"));
            if (_useRawSpool)
            {
                // 30 FPS smooth: никакого WebP-кодирования в потоке захвата — только сырой BGRA на диск.
                _rawSpool = new RawFrameSpool(_recordPath, width, height, DateTime.UtcNow);
                _stream = null;
                _writer = null;
            }
            else
            {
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
            }
            _handle = target.Handle;
            _fps = options.Fps;
            _targetWidth = width;
            _targetHeight = height;
            _frameDelay = TimeSpan.FromSeconds(1.0 / options.Fps);
            _frames = 0;
            _misses = 0;
            _captureMs = 0;
            _encodeMs = 0;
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
                _writer?.Dispose();
                _writer = null;
                _rawSpool?.Dispose();
                _rawSpool = null;
                _stream?.Dispose();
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
            if (_useRawSpool) _rawSpool!.AddFrame(first.Pixels, first.Stride, firstCapturedAt);
            else _writer!.AddFrame(first.Pixels, first.Stride, _frameDelay);
            _frames = 1;
            _lastFrameAt = firstCapturedAt;
            _snapshot = BuildSnapshot();
        }

        if (_useRawSpool)
        {
            _rawCaptureCancel = new CancellationTokenSource();
            var token = _rawCaptureCancel.Token;
            var handle = _handle;
            var captureWidth = _targetWidth;
            var captureHeight = _targetHeight;
            var captureFps = _fps;
            _ = Task.Run(() => RawCaptureLoop(handle, captureWidth, captureHeight, captureFps, token));
        }
        else
        {
            _frameTimer = new System.Timers.Timer(1000.0 / options.Fps)
            {
                AutoReset = true,
                Enabled = true,
            };
            _frameTimer.Elapsed += OnFrame;
        }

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
        string? rawSpoolPath = null;
        string finalPath = string.Empty;
        WebpOptimizeOptions? optimize = null;
        var autoConvert = false;
        var audioPath = string.Empty;

        lock (_gate)
        {
            if (!_recording && _writer is null && _rawSpool is null)
            {
                return _outputPath;
            }

            _recording = false;
            _rawCaptureCancel?.Cancel();
            _rawCaptureCancel?.Dispose();
            _rawCaptureCancel = null;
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
            if (_rawSpool is not null)
            {
                try
                {
                    _rawSpool.Complete(DateTime.UtcNow);
                }
                catch (Exception exception)
                {
                    _error = exception.Message;
                    Log.Error("спулер кадров не завершён", exception);
                }
                rawSpoolPath = _rawSpool.Path;
                _rawSpool.Dispose();
                _rawSpool = null;
            }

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
            else if (rawSpoolPath is not null)
            {
                _processing = true;
                _outputPath = _finalPath;
                finalPath = _finalPath;
                optimize = _optimize ?? new WebpOptimizeOptions(0, _fps > 0 ? _fps : 30, 0, false, _quality);
                autoConvert = _autoConvertMp4;
                audioPath = _audioPath;
                _message = "обработка WebP";
            }
            else if (_optimize is not null || _autoConvertMp4)
            {
                _processing = true;
                _outputPath = _finalPath;
                optimizeSource = _optimize is null ? null : _recordPath;
                finalPath = _finalPath;
                optimize = _optimize;
                autoConvert = _autoConvertMp4;
                audioPath = _audioPath;
                _message = _optimize is not null ? "обработка WebP" : "конвертация в MP4";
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
                  (snapshot.IsProcessing ? ", идёт обработка" : string.Empty) +
                  $", capture_avg_ms={(snapshot.Frames > 0 ? _captureMs / snapshot.Frames : 0):0.0}, encode_avg_ms={(snapshot.Frames > 0 ? _encodeMs / snapshot.Frames : 0):0.0}");
        Raise(snapshot);

        if (rawSpoolPath is not null && optimize is not null)
        {
            _ = Task.Run(() => RawFinishInBackground(rawSpoolPath, finalPath, optimize, autoConvert, audioPath));
        }
        else if ((optimizeSource is not null && optimize is not null) || autoConvert)
        {
            _ = Task.Run(() => FinishInBackground(optimizeSource, finalPath, optimize, autoConvert, audioPath));
        }

        return snapshot.OutputPath;
    }

    private void RawFinishInBackground(
        string spoolPath,
        string finalPath,
        WebpOptimizeOptions options,
        bool autoConvert,
        string audioPath)
    {
        var snapshot = _snapshot;
        var folder = Path.GetDirectoryName(finalPath) ?? AppConfig.BaseDirectory;
        var losslessWebp = Path.Combine(folder, Path.GetFileNameWithoutExtension(finalPath) + ".raw.webp");
        try
        {
            Log.Write("raw-спулер: " + spoolPath + " → lossless WebP effort 0 (" + losslessWebp + ")");
            RawFrameSpool.ToLosslessWebp(spoolPath, losslessWebp, Log.Write);
            FinishInBackground(losslessWebp, finalPath, options, autoConvert, audioPath);
        }
        catch (Exception exception)
        {
            Log.Error("обработка raw-спулера", exception);
            lock (_gate)
            {
                _processing = false;
                _isConvertingMp4 = false;
                _error = exception.Message;
                _message = "ошибка обработки";
                _outputPath = finalPath;
                _snapshot = BuildSnapshot();
                snapshot = _snapshot;
            }
            Raise(snapshot);
        }
        finally
        {
            try
            {
                if (File.Exists(spoolPath)) File.Delete(spoolPath);
            }
            catch
            {
                // Сырой спулер можно оставить, если файл занят.
            }
        }
    }

    private void FinishInBackground(
        string? optimizeSource,
        string finalPath,
        WebpOptimizeOptions? options,
        bool autoConvert,
        string audioPath)
    {
        var snapshot = _snapshot;
        var optimizeDone = false;
        string? rawToDelete = null;
        try
        {
            if (optimizeSource is not null && options is not null)
            {
                var result = WebpOptimizer.Optimize(optimizeSource, finalPath, options, Log.Write);
                optimizeDone = true;
                rawToDelete = optimizeSource;
                lock (_gate)
                {
                    _frames = result.Frames;
                    _targetWidth = result.Width;
                    _targetHeight = result.Height;
                    _elapsed = result.Duration;
                    _outputPath = finalPath;
                    _message = autoConvert ? "конвертация в MP4" : "готово";
                    _error = null;
                    _snapshot = BuildSnapshot();
                    snapshot = _snapshot;
                }
                Raise(snapshot);
            }

            if (autoConvert)
            {
                // Для пресетов с оптимизацией MP4 собираем из lossless исходника *.raw.webp:
                // H.264 — единственное сжатие с потерями, без предварительного lossy-WebP.
                var mp4Input = optimizeDone && optimizeSource is not null ? optimizeSource : finalPath;
                var mp4Path = Mp4Converter.DefaultOutputPath(finalPath);
                Log.Write("MP4: " + mp4Input + " → " + mp4Path +
                          (string.IsNullOrWhiteSpace(audioPath) ? ", без звука" : ", MP3 " + audioPath));
                lock (_gate)
                {
                    _isConvertingMp4 = true;
                    _mp4Percent = 0;
                    _message = "конвертация в MP4";
                    _snapshot = BuildSnapshot();
                }
                Raise(_snapshot);
                var result = Mp4Converter.Convert(
                    mp4Input,
                    mp4Path,
                    new Mp4ConversionOptions(audioPath, Mp4Converter.DefaultFps),
                    percent =>
                    {
                        lock (_gate)
                        {
                            _mp4Percent = percent;
                            _snapshot = BuildSnapshot();
                            snapshot = _snapshot;
                        }
                        Raise(snapshot);
                    });
                Log.Write($"MP4 готов: {result.OutputPath}, {result.Frames} кадров, {result.Width}×{result.Height}, " +
                          $"{result.OutputDuration.TotalSeconds:0.00} с, звук {(result.HasAudio ? "есть" : "нет")}, " +
                          $"{Math.Round(result.Bytes / 1024.0 / 1024.0, 2)} МБ");
                lock (_gate)
                {
                    _processing = false;
                    _isConvertingMp4 = false;
                    _mp4Percent = 100;
                    _mp4Path = result.OutputPath;
                    _outputPath = result.OutputPath;
                    _error = null;
                    _message = "MP4 готов";
                    _snapshot = BuildSnapshot();
                    snapshot = _snapshot;
                }
            }
            else if (optimizeDone)
            {
                lock (_gate)
                {
                    _processing = false;
                    _error = null;
                    _message = "готово";
                    _snapshot = BuildSnapshot();
                    snapshot = _snapshot;
                }
            }
        }
        catch (Exception exception)
        {
            Log.Error(autoConvert ? "обработка WebP / MP4" : "обработка WebP", exception);
            lock (_gate)
            {
                _processing = false;
                _isConvertingMp4 = false;
                _outputPath = optimizeDone || optimizeSource is null ? finalPath : optimizeSource;
                _error = exception.Message;
                _message = "ошибка обработки";
                _snapshot = BuildSnapshot();
                snapshot = _snapshot;
            }
        }
        finally
        {
            try
            {
                if (optimizeDone && rawToDelete is not null && File.Exists(rawToDelete)) File.Delete(rawToDelete);
            }
            catch
            {
                // Исходник можно оставить, если файл занят.
            }
        }

        Raise(snapshot);
    }

    /// <summary>
    /// Ручная конвертация выбранного WebP в MP4 (асинхронно, с тем же состоянием
    /// processing/error, что и автоконвертация). Возвращает сразу имя будущего MP4.
    /// </summary>
    public string StartManualConversion(string inputWebp, string? audioPath = null, string? outputMp4 = null, int fps = Mp4Converter.DefaultFps)
    {
        if (string.IsNullOrWhiteSpace(inputWebp) || !File.Exists(inputWebp))
            throw new FileNotFoundException("Не найден выбранный WebP.", inputWebp);
        if (!string.Equals(Path.GetExtension(inputWebp), ".webp", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Входной файл должен быть .webp.");
        if (!string.IsNullOrWhiteSpace(audioPath))
        {
            if (!File.Exists(audioPath)) throw new FileNotFoundException("Нет файла озвучки MP3.", audioPath);
            if (!string.Equals(Path.GetExtension(audioPath), ".mp3", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Озвучка должна быть в формате .mp3.");
        }
        fps = Math.Clamp(fps, 1, 60);
        var fullInput = Path.GetFullPath(inputWebp);
        var fullOutput = string.IsNullOrWhiteSpace(outputMp4)
            ? Mp4Converter.DefaultOutputPath(fullInput)
            : Path.GetFullPath(outputMp4);
        if (string.Equals(fullInput, fullOutput, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Выходной MP4 не может совпадать с исходным WebP.");
        var fullAudio = string.IsNullOrWhiteSpace(audioPath) ? string.Empty : Path.GetFullPath(audioPath);
        var snapshot = BuildSnapshot();
        lock (_gate)
        {
            if (_recording) throw new InvalidOperationException("Сначала остановите запись.");
            if (_processing) throw new InvalidOperationException("Идёт обработка предыдущего файла, подождите.");
            _processing = true;
            _isConvertingMp4 = true;
            _mp4Percent = 0;
            _mp4Path = string.Empty;
            _error = null;
            _message = "конвертация в MP4";
            _outputPath = fullOutput;
            _snapshot = BuildSnapshot();
            snapshot = _snapshot;
        }
        Log.Write("MP4 вручную: " + fullInput + " → " + fullOutput +
                  (fullAudio.Length == 0 ? ", без звука" : ", MP3 " + fullAudio) + ", " + fps + " FPS");
        Raise(snapshot);
        _ = Task.Run(() => ManualMp4InBackground(fullInput, fullAudio, fullOutput, fps));
        return fullOutput;
    }

    private void ManualMp4InBackground(string inputWebp, string audioPath, string outputMp4, int fps)
    {
        RecorderSnapshot snapshot;
        try
        {
            var result = Mp4Converter.Convert(
                inputWebp,
                outputMp4,
                new Mp4ConversionOptions(string.IsNullOrWhiteSpace(audioPath) ? null : audioPath, fps),
                percent =>
                {
                    lock (_gate)
                    {
                        _mp4Percent = percent;
                        _snapshot = BuildSnapshot();
                        snapshot = _snapshot;
                    }
                    Raise(snapshot);
                });
            Log.Write($"MP4 готов: {result.OutputPath}, {result.Frames} кадров, {result.Width}×{result.Height}, " +
                      $"{result.OutputDuration.TotalSeconds:0.00} с, звук {(result.HasAudio ? "есть" : "нет")}, " +
                      $"{Math.Round(result.Bytes / 1024.0 / 1024.0, 2)} МБ");
            lock (_gate)
            {
                _processing = false;
                _isConvertingMp4 = false;
                _mp4Percent = 100;
                _mp4Path = result.OutputPath;
                _outputPath = result.OutputPath;
                _error = null;
                _message = "MP4 готов";
                _snapshot = BuildSnapshot();
                snapshot = _snapshot;
            }
        }
        catch (Exception exception)
        {
            Log.Error("конвертация MP4", exception);
            lock (_gate)
            {
                _processing = false;
                _isConvertingMp4 = false;
                _error = exception.Message;
                _message = "ошибка MP4";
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

                var captureWatch = Stopwatch.StartNew();
                var captured = _capture.TryCapture(_handle, _targetWidth, _targetHeight, out var frame, out error);
                captureWatch.Stop();
                _captureMs += captureWatch.Elapsed.TotalMilliseconds;
                if (!captured || frame is null)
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
                    var encodeWatch = Stopwatch.StartNew();
                    _writer.AddFrame(frame.Pixels, frame.Stride, delay);
                    encodeWatch.Stop();
                    _encodeMs += encodeWatch.Elapsed.TotalMilliseconds;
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

    /// <summary>
    /// Отдельный высокоточный цикл захвата для smooth30: не привязан к дискретным тикам
    /// System.Timers и не блокируется кодированием WebP. Цель — 30 кадров/с с реальными
    /// интервалами по Stopwatch; если кадр занял чуть больше 33 мс, следующий берётся сразу,
    /// без пропуска целого такта и без рывка в 66 мс.
    /// </summary>
    private void RawCaptureLoop(IntPtr handle, int width, int height, int fps, CancellationToken token)
    {
        try
        {
            var clock = Stopwatch.StartNew();
            var interval = 1000.0 / Math.Max(1, fps);
            long index = 1;
            while (!token.IsCancellationRequested)
            {
                var target = index * interval;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var remain = target - clock.Elapsed.TotalMilliseconds;
                    if (remain <= 0) break;
                    if (remain > 3) Thread.Sleep((int)Math.Min(remain - 1, 10));
                    else Thread.SpinWait(80);
                }

                var ok = _capture.TryCapture(handle, width, height, out var frame, out var error);
                var capturedAt = DateTime.UtcNow;
                if (!ok || frame is null)
                {
                    var fatal = false;
                    lock (_gate)
                    {
                        if (!_recording) break;
                        _misses++;
                        if (_misses >= Math.Max(30, fps)) fatal = true;
                    }
                    if (fatal)
                    {
                        StopAndSave("окно недоступно", error);
                        return;
                    }
                    index = Math.Max(index + 1, (long)Math.Floor(clock.Elapsed.TotalMilliseconds / interval));
                    continue;
                }

                var frames = 0;
                lock (_gate)
                {
                    if (!_recording || _rawSpool is null) break;
                    _captureMs += interval;
                    _lastFrameAt = capturedAt;
                    _rawSpool.AddFrame(frame.Pixels, frame.Stride, capturedAt);
                    _frames++;
                    _misses = 0;
                    frames = _frames;
                    if (frames % Math.Max(1, fps) == 0) _snapshot = BuildSnapshot();
                }
                if (frames > 0 && frames % Math.Max(1, fps) == 0) Raise(_snapshot);
                index++;
                var elapsed = clock.Elapsed.TotalMilliseconds;
                if (index * interval < elapsed - interval)
                    index = (long)Math.Floor(elapsed / interval) + 1;
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка записи.
        }
        catch (Exception exception)
        {
            Log.Error("поток raw-захвата", exception);
            try { StopAndSave("ошибка записи", exception.Message); } catch { }
        }
    }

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
            _message,
            _mp4Path,
            _mp4Percent,
            _isConvertingMp4);
    }

    private void Raise(RecorderSnapshot snapshot) =>
        StateChanged?.Invoke(this, snapshot);
}
