using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using HRDB.Models;

namespace HRDB.Data;

/// <summary>
/// Контекст кадровой базы Sklad_v1_HR: ASP.NET Identity + существующая
/// таблица сотрудников.
/// </summary>
public class HRContext : IdentityDbContext<ApplicationUser>
{
    public HRContext(DbContextOptions<HRContext> options) : base(options)
    {
    }

    public DbSet<Сотрудник> Сотрудники => Set<Сотрудник>();
    public DbSet<Специальность> Специальности => Set<Специальность>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Специальность>(entity =>
        {
            // Таблица уже создана скриптами db/pg_sklad_v1_hr, EF её не создаёт.
            entity.ToTable("Специальность", table => table.ExcludeFromMigrations());
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Название).HasMaxLength(100).IsRequired();
        });

        builder.Entity<Сотрудник>(entity =>
        {
            // Таблица уже создана скриптами db/pg_sklad_v1_hr, EF её не создаёт.
            entity.ToTable("Сотрудник", table => table.ExcludeFromMigrations());
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Guid).HasDefaultValueSql("gen_random_uuid()");
            entity.HasIndex(e => e.Guid).IsUnique();
            // В БД колонка varchar(200); модель приведена к схеме.
            entity.Property(e => e.Имя).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Адрес).HasMaxLength(200);
            entity.Property(e => e.Телефон).HasMaxLength(36);
            entity.HasOne(e => e.Специальность)
                .WithMany(s => s.Сотрудники)
                .HasForeignKey(e => e.СпециальностьId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(e => e.Фио).HasMaxLength(200);
            entity.Property(e => e.ДатаСоздания)
                .HasColumnType("timestamptz")
                .HasDefaultValueSql("now()");

            // Учётка без сотрудника невозможна; один сотрудник — одна учётка.
            entity.HasOne(e => e.Сотрудник)
                .WithMany(s => s.ApplicationUsers)
                .HasForeignKey(e => e.СотрудникId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => e.СотрудникId).IsUnique();
        });
    }
}
