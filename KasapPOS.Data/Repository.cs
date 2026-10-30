using System.Linq.Expressions;
using KasapPOS.Core;
using Microsoft.EntityFrameworkCore;

namespace KasapPOS.Data;

public class Repository<T> : IRepository<T> where T : BaseEntity
{
    protected readonly AppDbContext Context;
    protected readonly DbSet<T> DbSet;

    public Repository(AppDbContext context)
    {
        Context = context;
        DbSet = context.Set<T>();
    }

    public virtual async Task<T?> GetByIdAsync(int id, params Expression<Func<T, object?>>[] includes)
    {
        IQueryable<T> query = DbSet.Where(e => e.Id == id && !e.IsDeleted);
        foreach (var include in includes)
        {
            query = query.Include(include);
        }

        return await query.FirstOrDefaultAsync();
    }

    // Reload tracked cards inside a transaction before checking a money/stock balance.
    public virtual async Task<T?> GetFreshByIdAsync(int id)
    {
        var entity = await DbSet.FindAsync(id);
        if (entity == null) return null;
        await Context.Entry(entity).ReloadAsync();
        return Context.Entry(entity).State == EntityState.Detached || entity.IsDeleted ? null : entity;
    }

    public virtual async Task<IEnumerable<T>> GetAllAsync(params Expression<Func<T, object?>>[] includes)
    {
        IQueryable<T> query = DbSet.Where(e => !e.IsDeleted);
        foreach (var include in includes) query = query.Include(include);
        return await query.ToListAsync();
    }

    // Read current persisted state without reusing tracked snapshots.
    public virtual async Task<IReadOnlyList<T>> ListReadOnlyAsync(Expression<Func<T, bool>> predicate,
        params Expression<Func<T, object?>>[] includes)
    {
        IQueryable<T> query = DbSet.AsNoTracking().Where(e => !e.IsDeleted).Where(predicate);
        foreach (var include in includes) query = query.Include(include);
        return await query.ToListAsync();
    }

    public virtual async Task<T?> FindAsync(Expression<Func<T, bool>> predicate, params Expression<Func<T, object?>>[] includes)
    {
        IQueryable<T> query = DbSet.Where(e => !e.IsDeleted).Where(predicate);
        foreach (var include in includes)
        {
            query = query.Include(include);
        }

        return await query.FirstOrDefaultAsync();
    }

    // Only historical operations such as refunds should use this. It does not
    // reactivate a deleted card or expose it to a new sale.
    public virtual Task<T?> GetHistoricalByIdAsync(int id) =>
        DbSet.FirstOrDefaultAsync(e => e.Id == id);

    public virtual async Task<T> AddAsync(T entity)
    {
        entity.CreatedAt = DateTime.Now;
        entity.IsDeleted = false;
        var entry = await DbSet.AddAsync(entity);
        return entry.Entity;
    }

    public virtual async Task<T> UpdateAsync(T entity)
    {
        entity.UpdatedAt = DateTime.Now;
        DbSet.Attach(entity);
        Context.Entry(entity).State = EntityState.Modified;
        return entity;
    }

    public virtual async Task DeleteAsync(int id)
    {
        var entity = await DbSet.FindAsync(id);
        if (entity != null)
        {
            entity.IsDeleted = true;
            entity.IsActive = false;
            entity.UpdatedAt = DateTime.Now;
        }
    }

    public virtual async Task<bool> ExistsAsync(int id)
    {
        return await DbSet.AnyAsync(e => e.Id == id && !e.IsDeleted);
    }

    public virtual async Task SaveChangesAsync()
    {
        await Context.SaveChangesAsync();
    }
}
