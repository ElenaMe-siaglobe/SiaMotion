/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Net.Http.Json;

namespace SiaMotion.Services;

/// <summary>
/// Одна копия на пользовательскую сессию. Вторая копия не открывает окно,
/// а просит первую показать настройки через локальный API.
/// </summary>
internal static class SingleInstance
{
    private static Mutex? _mutex;

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(2),
    };

    public static bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(true, @"Local\SiaMotion_SingleInstance", out var createdNew);
            return createdNew;
        }
        catch (Exception exception)
        {
            Log.Error("мьютекс одной копии", exception);
            return true;
        }
    }

    public static void ShowFirst(int port)
    {
        var token = ApiToken.Read();
        if (string.IsNullOrWhiteSpace(token))
        {
            Log.Write("вторая копия: токен не найден, просьба не отправлена");
            return;
        }

        var url = $"http://127.0.0.1:{port}/api/window";
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Add("X-Sia-Token", token);
                using var response = Http.Send(request);
                if (response.IsSuccessStatusCode)
                {
                    Log.Write("вторая копия: первая показала настройки");
                    return;
                }
            }
            catch
            {
                // Первая копия ещё поднимает API — повторяем.
            }

            Thread.Sleep(300);
        }

        Log.Write("вторая копия: первая не ответила");
    }
}
