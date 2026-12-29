using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Options;
using Redactor.Application.Common;
using Redactor.Application.Detection;
using Redactor.Infrastructure.Persistence;

namespace Redactor.Infrastructure.Llm;

/// <summary>A cached model reply. It quotes document text, so it is purged after the retention period.</summary>
public sealed class LlmCacheEntry
{
    public string Key { get; init; } = string.Empty;

    public string Reply { get; init; } = string.Empty;

    public int InputTokens { get; init; }

    public int OutputTokens { get; init; }

    public DateTime CreatedAtUtc { get; init; }
}

/// <summary>Tokens used on one agency day, by every document together.</summary>
public sealed class LlmUsageDay
{
    public DateOnly Day { get; init; }

    public long Tokens { get; init; }

    public int Calls { get; init; }
}

public sealed class DbLlmCache(RedactorDbContext db, IAgencyClock clock) : ILlmCache
{
    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        db.LlmCacheEntries.AsNoTracking().Where(e => e.Key == key).Select(e => e.Reply).FirstOrDefaultAsync(cancellationToken);

    public async Task SetAsync(string key, string reply, int inputTokens, int outputTokens, CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;

        // One statement, so a concurrent run storing the same key is not an error.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO dbo.LlmCacheEntries ([Key], Reply, InputTokens, OutputTokens, CreatedAtUtc)
            SELECT {key}, {reply}, {inputTokens}, {outputTokens}, {now}
            WHERE NOT EXISTS (SELECT 1 FROM dbo.LlmCacheEntries WITH (UPDLOCK, HOLDLOCK) WHERE [Key] = {key});
            """,
            cancellationToken);
    }
}

/// <summary>
/// The daily budget in one row per agency day. A reservation is a single conditional UPDATE, so instances
/// running at the same time cannot overspend it together.
/// </summary>
public sealed class DbLlmBudget(RedactorDbContext db, IAgencyClock clock, IOptions<LlmOptions> options) : ILlmBudget
{
    public async Task<bool> TryReserveAsync(int tokens, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        var day = clock.Today;
        var limit = options.Value.DailyTokenBudget;
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                IF NOT EXISTS (SELECT 1 FROM dbo.LlmUsage WITH (UPDLOCK, HOLDLOCK) WHERE [Day] = {day})
                    INSERT INTO dbo.LlmUsage ([Day], Tokens, Calls) VALUES ({day}, 0, 0);
                """,
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            // Another instance created today's row first.
        }

        var reserved = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE dbo.LlmUsage SET Tokens = Tokens + {tokens}, Calls = Calls + 1
            WHERE [Day] = {day} AND Tokens + {tokens} <= {limit};
            """,
            cancellationToken);
        return reserved == 1;
    }

    public async Task SettleAsync(int reserved, int used, CancellationToken cancellationToken = default)
    {
        var delta = used - reserved;
        if (delta == 0)
        {
            return;
        }

        var day = clock.Today;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.LlmUsage SET Tokens = CASE WHEN Tokens + {delta} < 0 THEN 0 ELSE Tokens + {delta} END WHERE [Day] = {day};",
            cancellationToken);
    }

    public async Task<IReadOnlyList<LlmUsageDto>> RecentAsync(int days, CancellationToken cancellationToken = default)
    {
        var from = clock.Today.AddDays(-Math.Max(0, days - 1));
        return await db.LlmUsage.AsNoTracking()
            .Where(u => u.Day >= from)
            .OrderByDescending(u => u.Day)
            .Select(u => new LlmUsageDto(u.Day, u.Tokens, u.Calls))
            .ToListAsync(cancellationToken);
    }
}

internal sealed class LlmCacheEntryConfiguration : IEntityTypeConfiguration<LlmCacheEntry>
{
    public void Configure(EntityTypeBuilder<LlmCacheEntry> builder)
    {
        builder.ToTable("LlmCacheEntries");
        builder.HasKey(e => e.Key);
        builder.Property(e => e.Key).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        builder.Property(e => e.Reply).HasColumnType("nvarchar(max)");
        builder.HasIndex(e => e.CreatedAtUtc);
    }
}

internal sealed class LlmUsageDayConfiguration : IEntityTypeConfiguration<LlmUsageDay>
{
    public void Configure(EntityTypeBuilder<LlmUsageDay> builder)
    {
        builder.ToTable("LlmUsage");
        builder.HasKey(u => u.Day);
    }
}
