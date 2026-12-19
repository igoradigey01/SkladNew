using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using SkladApi.Services;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public class HealthController : ControllerBase
{
    private readonly string _connectionString;
    private readonly IWhisperTranscriber _whisper;

    public HealthController(
        IConfiguration configuration,
        IWhisperTranscriber whisper)
    {
        _connectionString = configuration.GetConnectionString("SkladDb") ?? string.Empty;
        _whisper = whisper;
    }

    /// <summary>
    /// Диагностика: версия PostgreSQL, доступность pgvector и статус внешнего
    /// сервера распознавания речи (X-01 Whisper).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, object?>();

        try
        {
            await using var connection = new NpgsqlConnection(_connectionString);

            var version = await connection.ExecuteScalarAsync<string>("SELECT version()");
            result["db"] = version?.Split('\n')[0].Trim();

            result["vectorExtension"] = await TryScalarAsync(
                connection,
                "SELECT extversion FROM pg_extension WHERE extname = 'vector'");

            result["vectorType"] = await TryScalarAsync(
                connection,
                "SELECT CAST('[1.0,2.0]' AS vector(2))::text");
        }
        catch (Exception exception)
        {
            result["db"] = $"error: {exception.Message}";
        }

        result["whisper"] = await GetWhisperStatusAsync(cancellationToken);

        return Ok(result);
    }

    private async Task<object> GetWhisperStatusAsync(CancellationToken cancellationToken)
    {
        var configured = _whisper.IsConfigured;
        var available = false;

        if (configured)
        {
            try
            {
                available = await _whisper.IsAvailableAsync(cancellationToken);
            }
            catch (Exception)
            {
                available = false;
            }
        }

        return new
        {
            configured,
            available,
            model = _whisper.Model,
            endpoint = _whisper.Endpoint,
        };
    }

    private static async Task<object?> TryScalarAsync(NpgsqlConnection connection, string sql)
    {
        try
        {
            return await connection.ExecuteScalarAsync<object>(sql);
        }
        catch (Exception exception)
        {
            return $"error: {exception.Message.Split('\n')[0]}";
        }
    }
}
