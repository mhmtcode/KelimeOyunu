using System.Data.Common;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-103: aktif kelimeler bellekte. Bölüm açılışı kelime tablosunu her seferinde okumaz.
/// Liste ilk istekte bir kez yüklenir (aynı anda gelenler aynı yüklemeyi bekler) ve bir kelime değişince
/// <see cref="WordCacheInterceptor"/> tarafından boşaltılır.
/// Bütün oyuncular aynı nesneleri kullanır: buradan gelen kelime değiştirilmez, düzenleme GameDbContext üzerinden yapılır.
/// </summary>
public class WordCache(IServiceScopeFactory scopes)
{
    public sealed record Snapshot(IReadOnlyDictionary<int, Word> ById, ILookup<string, Word> ByCefr);

    private Lazy<Task<Snapshot>>? _current;

    public async Task<Snapshot> GetAsync()
    {
        var mine = Volatile.Read(ref _current);
        if (mine is null)
        {
            var created = new Lazy<Task<Snapshot>>(LoadAsync);
            mine = Interlocked.CompareExchange(ref _current, created, null) ?? created;
        }
        try { return await mine.Value; }
        catch
        {
            Interlocked.CompareExchange(ref _current, null, mine);   // hatalı yükleme saklanmaz, sonraki istek yeniden dener
            throw;
        }
    }

    /// <summary>Sonraki istek listeyi yeniden okur. O sırada süren eski bir yükleme yeni listenin yerine geçemez.</summary>
    public void Invalidate() => Volatile.Write(ref _current, null);

    private async Task<Snapshot> LoadAsync()
    {
        using var scope = scopes.CreateScope();
        var words = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Words.AsNoTracking().Where(w => w.IsActive).ToListAsync();
        return new Snapshot(words.ToDictionary(w => w.Id), words.ToLookup(w => w.Cefr));
    }
}

/// <summary>
/// Bir Word eklenip değiştirilip silinince önbelleği boşaltan tek nokta (panel, içe aktarma, kelimeler.txt).
/// İşlem (transaction) içindeyse kayıt ancak onaylanınca görünür; bu yüzden boşaltma onaydan sonra yapılır.
/// Her DbContext için ayrı nesne oluşturulur. ExecuteUpdate/ExecuteDelete ve ham SQL buradan geçmez:
/// Words tablosunda kullanılırsa ardından WordCache.Invalidate() çağrılmalı.
/// </summary>
public sealed class WordCacheInterceptor(WordCache cache) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private bool _pending;

    private void Detect(DbContext? db) =>
        _pending |= db?.ChangeTracker.Entries<Word>().Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) == true;

    private void Flush()
    {
        if (!_pending) return;
        _pending = false;
        cache.Invalidate();
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> result)
    {
        Detect(e.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Detect(e.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData e, int result)
    {
        if (e.Context?.Database.CurrentTransaction is null) Flush();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData e, int result, CancellationToken ct = default) =>
        ValueTask.FromResult(SavedChanges(e, result));

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData e) => Flush();

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData e, CancellationToken ct = default)
    {
        Flush();
        return Task.CompletedTask;
    }
}
