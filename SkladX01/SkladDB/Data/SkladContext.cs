using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SkladDB.Models;
using SkladDB.Services;

namespace SkladDB.Data;

/// <summary>
/// Контекст основной базы Sklad_v4.1.1. Аудит включается только для
/// транзакционных таблиц и основных справочников (Группы 1 и 2).
/// </summary>
public class SkladContext : DbContext
{
    private readonly ICurrentUserService _currentUserService;

    public SkladContext(
        DbContextOptions<SkladContext> options,
        ICurrentUserService currentUserService)
        : base(options)
    {
        _currentUserService = currentUserService;
    }

    public DbSet<Приход> Приходы => Set<Приход>();
    public DbSet<Расход> Расходы => Set<Расход>();
    public DbSet<Деньги> Деньги => Set<Деньги>();
    public DbSet<НакладнаяРасход> НакладныеРасходы => Set<НакладнаяРасход>();
    public DbSet<Сделка> Сделки => Set<Сделка>();
    public DbSet<Расхождение> Расхождения => Set<Расхождение>();
    public DbSet<Ревизия> Ревизии => Set<Ревизия>();
    public DbSet<Номенклатура> Номенклатуры => Set<Номенклатура>();
    public DbSet<ТоварВитрины> ТоварыВитрины => Set<ТоварВитрины>();
    public DbSet<КатегорияСайта> КатегорииСайта => Set<КатегорияСайта>();
    public DbSet<ГруппаНоменклатуры> ГруппыНоменклатуры => Set<ГруппаНоменклатуры>();
    public DbSet<ФотоВитрины> ФотоВитрины => Set<ФотоВитрины>();
    public DbSet<ФотоНоменклатуры> ФотоНоменклатуры => Set<ФотоНоменклатуры>();
    public DbSet<ВитринныйАтрибут> ВитринныеАтрибуты => Set<ВитринныйАтрибут>();
    public DbSet<ЗначениеВитринногоАтрибута> ЗначенияВитринныхАтрибутов =>
        Set<ЗначениеВитринногоАтрибута>();
    public DbSet<Клиент> Клиенты => Set<Клиент>();
    public DbSet<Поставщик> Поставщики => Set<Поставщик>();
    public DbSet<НастройкиКонтрагентов> НастройкиКонтрагентов => Set<НастройкиКонтрагентов>();
    public DbSet<Склад> Склады => Set<Склад>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public override int SaveChanges()
    {
        return SaveChanges(true);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyAudit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return SaveChangesAsync(true, cancellationToken);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyAudit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<Приход>(entity =>
        {
            entity.ToTable("Приход");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Date).HasColumnType("timestamptz");
            entity.Property(e => e.Quantity).HasPrecision(18, 3);
            entity.Property(e => e.Price).HasPrecision(18, 2);
            entity.Property(e => e.Sum).HasPrecision(18, 2);
            entity.Property(e => e.Comment).HasMaxLength(1000);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Расход>(entity =>
        {
            entity.ToTable("Расход");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Date).HasColumnType("timestamptz");
            entity.Property(e => e.Quantity).HasPrecision(18, 3);
            entity.Property(e => e.Price).HasPrecision(18, 2);
            entity.Property(e => e.Sum).HasPrecision(18, 2);
            entity.Property(e => e.Comment).HasMaxLength(1000);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Деньги>(entity =>
        {
            entity.ToTable("Деньги");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Date).HasColumnType("timestamptz");
            entity.Property(e => e.Sum).HasPrecision(18, 2);
            entity.Property(e => e.CounterpartyType).HasDefaultValue(0);
            entity.Property(e => e.PaymentMethod).HasDefaultValue(1);
            entity.Property(e => e.НомерДокумента).HasMaxLength(60);
            entity.Property(e => e.Comment).HasMaxLength(1000);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<НакладнаяРасход>(entity =>
        {
            entity.ToTable("НакладнаяРасход");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Номер).HasMaxLength(40).IsRequired();
            entity.Property(e => e.Дата).HasColumnType("timestamptz");
            entity.Property(e => e.Комментарий).HasMaxLength(1000);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Сделка>(entity =>
        {
            entity.ToTable("Сделка");
            entity.HasKey(e => e.КодСделки);
            entity.Property(e => e.КодСделки).ValueGeneratedNever();
            entity.Property(e => e.НомерСделки).HasMaxLength(40).ValueGeneratedOnAdd();
            entity.Property(e => e.Дата).HasColumnType("timestamptz").HasDefaultValueSql("now()");
            entity.Property(e => e.Комментарий).HasMaxLength(1000);
            entity.Property(e => e.Активна).HasDefaultValue(true);
            entity.HasIndex(e => e.НомерСделки).IsUnique();
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Расхождение>(entity =>
        {
            entity.ToTable("Расхождение");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.КодРевизии).HasMaxLength(60).IsRequired();
            entity.Property(e => e.AccountingValue).HasPrecision(18, 3);
            entity.Property(e => e.ActualValue).HasPrecision(18, 3);
            entity.Property(e => e.Delta).HasPrecision(19, 3)
                .HasComputedColumnSql("\"ActualValue\" - \"AccountingValue\"", stored: true);
            entity.Property(e => e.Comment).HasMaxLength(1000);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Ревизия>(entity =>
        {
            entity.ToTable("Ревизия");
            entity.HasKey(e => e.Code);
            entity.Property(e => e.Code).HasMaxLength(60).ValueGeneratedNever();
            entity.Property(e => e.DateStart).HasColumnType("date");
            entity.Property(e => e.DateEnd).HasColumnType("date");
            entity.Property(e => e.DateCreated).HasColumnType("timestamptz").HasDefaultValueSql("now()");
            entity.Property(e => e.UETR).HasDefaultValueSql("gen_random_uuid()");
            entity.Property(e => e.Comment).HasMaxLength(1000);
            entity.HasIndex(e => e.UETR).IsUnique();
            entity.HasOne(e => e.Склад)
                .WithMany()
                .HasForeignKey(e => e.СкладId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasMany(e => e.Расхождения)
                .WithOne()
                .HasForeignKey(e => e.КодРевизии)
                .OnDelete(DeleteBehavior.Cascade);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Номенклатура>(entity =>
        {
            entity.ToTable("Номенклатура");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Guid).HasDefaultValueSql("gen_random_uuid()");
            entity.HasIndex(e => e.Guid).IsUnique();
            entity.Property(e => e.Код).HasMaxLength(40).IsRequired();
            entity.HasIndex(e => e.Код).IsUnique();
            entity.Property(e => e.Артикул).HasMaxLength(100);
            entity.Property(e => e.Название).HasMaxLength(400).IsRequired();
            entity.Property(e => e.КраткоеНазвание).HasMaxLength(100);
            entity.Property(e => e.ЦенаЗакупочная).HasPrecision(18, 2);
            entity.Property(e => e.ЦенаПродажная).HasPrecision(18, 2);
            entity.Property(e => e.ЦенаОптовая).HasPrecision(18, 2);
            entity.Property(e => e.МинимальныйОстаток).HasPrecision(18, 3);
            entity.Property(e => e.МаксимальныйОстаток).HasPrecision(18, 3);
            entity.Property(e => e.СтранаПроисхождения).HasMaxLength(100);
            entity.Property(e => e.Описание).HasMaxLength(2000);
            entity.Property(e => e.Активен).HasDefaultValue(true);
            entity.Property(e => e.ПоказыватьВМагазине).HasDefaultValue(false);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<ТоварВитрины>(entity =>
        {
            entity.ToTable("ТоварВитрины");
            entity.HasKey(e => e.НоменклатураId);
            entity.Property(e => e.НоменклатураId).ValueGeneratedNever();
            entity.Property(e => e.Опубликован).HasDefaultValue(false);
            entity.Property(e => e.НазваниеВитрины).HasMaxLength(200);
            entity.Property(e => e.Slug).HasMaxLength(160);
            entity.HasIndex(e => e.Slug).IsUnique().HasFilter("\"Slug\" IS NOT NULL");
            entity.Property(e => e.КраткоеОписание).HasMaxLength(500);
            entity.Property(e => e.ПолноеОписание).HasMaxLength(4000);
            entity.Property(e => e.MetaTitle).HasMaxLength(200);
            entity.Property(e => e.SeoОписание).HasMaxLength(1000);
            entity.Property(e => e.Наценка).HasPrecision(18, 2);
            entity.Property(e => e.Порядок).HasDefaultValue(0);
            entity.HasIndex(e => new { e.Опубликован, e.Порядок });
            entity.HasIndex(e => e.КатегорияСайтаId);
            entity.Property(e => e.ДатаСоздания)
                .HasColumnType("timestamptz")
                .HasDefaultValueSql("now()");
            entity.Property(e => e.ДатаИзменения).HasColumnType("timestamptz");
            entity.HasOne(e => e.Номенклатура)
                .WithMany()
                .HasForeignKey(e => e.НоменклатураId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<КатегорияСайта>()
                .WithMany()
                .HasForeignKey(e => e.КатегорияСайтаId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<КатегорияСайта>(entity =>
        {
            entity.ToTable("КатегорииСайта");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Название).HasMaxLength(150).IsRequired();
            entity.Property(e => e.Slug).HasMaxLength(160).IsRequired();
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.Property(e => e.ОбложкаПуть).HasMaxLength(500);
            entity.Property(e => e.Порядок).HasDefaultValue(0);
            entity.Property(e => e.Показывать).HasDefaultValue(true);
            entity.Property(e => e.MetaTitle).HasMaxLength(200);
            entity.Property(e => e.MetaDescription).HasMaxLength(500);
            entity.HasIndex(e => e.СкладскаяГруппаId)
                .IsUnique()
                .HasFilter("\"СкладскаяГруппаId\" IS NOT NULL");
            entity.HasIndex(e => new { e.РодительId, e.Порядок });
            entity.HasOne<КатегорияСайта>()
                .WithMany()
                .HasForeignKey(e => e.РодительId)
                .OnDelete(DeleteBehavior.NoAction);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<ГруппаНоменклатуры>(entity =>
        {
            entity.ToTable("ГруппаНоменклатуры");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Название).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Активен).HasDefaultValue(true);
        });

        modelBuilder.Entity<ФотоВитрины>(entity =>
        {
            entity.ToTable("ФотоВитрины");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.ОтносительныйПуть)
                .HasMaxLength(500)
                .IsRequired();
            entity.Property(e => e.ОригинальноеИмя)
                .HasMaxLength(255)
                .IsRequired();
            entity.Property(e => e.ContentType)
                .HasMaxLength(100)
                .IsRequired();
            entity.Property(e => e.Alt).HasMaxLength(300);
            entity.Property(e => e.ЭтоГлавное).HasDefaultValue(false);
            entity.Property(e => e.Порядок).HasDefaultValue(0);
            entity.Property(e => e.ДатаСоздания)
                .HasColumnType("timestamptz")
                .HasDefaultValueSql("now()");
            entity.Property(e => e.ДатаИзменения).HasColumnType("timestamptz");
            entity.HasIndex(e => new { e.НоменклатураId, e.Порядок });
            entity.HasIndex(e => e.НоменклатураId)
                .IsUnique()
                .HasFilter("\"ЭтоГлавное\" = true")
                .HasDatabaseName("UX_ФотоВитрины_Главное");
            entity.HasOne(e => e.Номенклатура)
                .WithMany()
                .HasForeignKey(e => e.НоменклатураId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ФотоНоменклатуры>(entity =>
        {
            entity.ToTable("ФотоНоменклатуры");
            entity.HasKey(e => e.НоменклатураId);
            entity.Property(e => e.НоменклатураId).ValueGeneratedNever();
            entity.Property(e => e.ОтносительныйПуть)
                .HasMaxLength(500)
                .IsRequired();
            entity.Property(e => e.ОригинальноеИмя).HasMaxLength(255);
            entity.Property(e => e.ContentType).HasMaxLength(100);
            entity.Property(e => e.ДатаСоздания)
                .HasColumnType("timestamptz")
                .HasDefaultValueSql("now()");
            entity.Property(e => e.ДатаИзменения).HasColumnType("timestamptz");
            entity.HasOne(e => e.Номенклатура)
                .WithMany()
                .HasForeignKey(e => e.НоменклатураId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ВитринныйАтрибут>(entity =>
        {
            entity.ToTable("ВитринныйАтрибут");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Название).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Код).HasMaxLength(100).IsRequired();
            entity.HasIndex(e => e.Название).IsUnique();
            entity.HasIndex(e => e.Код).IsUnique();
            entity.Property(e => e.ПоказыватьВФильтрах).HasDefaultValue(false);
            entity.Property(e => e.Порядок).HasDefaultValue(0);
            entity.Property(e => e.ДатаСоздания)
                .HasColumnType("timestamptz")
                .HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<ЗначениеВитринногоАтрибута>(entity =>
        {
            entity.ToTable("ЗначениеВитринногоАтрибута");
            entity.HasKey(e => new { e.НоменклатураId, e.АтрибутId });
            entity.Property(e => e.Значение).HasMaxLength(500).IsRequired();
            entity.Property(e => e.Порядок).HasDefaultValue(0);
            entity.HasIndex(e => new { e.АтрибутId, e.Значение });
            entity.HasOne(e => e.Номенклатура)
                .WithMany()
                .HasForeignKey(e => e.НоменклатураId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Атрибут)
                .WithMany()
                .HasForeignKey(e => e.АтрибутId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Клиент>(entity =>
        {
            entity.ToTable("Клиент");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Псевдоним).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Фио).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Телефон).HasMaxLength(36).IsRequired();
            entity.Property(e => e.Город).HasMaxLength(100).IsRequired();
            entity.Property(e => e.ПределКредита).HasPrecision(18, 2).HasDefaultValue(10000m);
            entity.Property(e => e.Активен).HasDefaultValue(true);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Поставщик>(entity =>
        {
            entity.ToTable("Поставщик");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Название).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Город).HasMaxLength(100);
            entity.Property(e => e.Телефон).HasMaxLength(36);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<НастройкиКонтрагентов>(entity =>
        {
            entity.ToTable("НастройкиКонтрагентов");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.РазрешитьКлиентов).HasDefaultValue(true);
            entity.Property(e => e.РазрешитьПоставщиков).HasDefaultValue(true);
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<Склад>(entity =>
        {
            entity.ToTable("Склад");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Название).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Псевдоним).HasMaxLength(20).IsRequired();
            ConfigureAudit(entity);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLog");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.EntityType).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Action).HasMaxLength(20).IsRequired();
            entity.Property(e => e.ChangedByEmployeeName).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Timestamp)
                .HasColumnType("timestamptz")
                .HasDefaultValueSql("now()");
            entity.HasIndex(e => e.Timestamp);
            entity.HasIndex(e => new { e.EntityType, e.EntityId });
        });
    }

    private static void ConfigureAudit<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : AuditableEntity
    {
        entity.Property(e => e.СоздалId).HasMaxLength(450);
        entity.Property(e => e.ИзменилId).HasMaxLength(450);
        entity.Property(e => e.ДатаСоздания)
            .HasColumnType("timestamptz")
            .HasDefaultValueSql("now()");
        entity.Property(e => e.ДатаИзменения).HasColumnType("timestamptz");
    }

    private void ApplyAudit()
    {
        var userId = _currentUserService.UserId;
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<IAuditable>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.СоздалId = userId;
                    entry.Entity.ДатаСоздания = now;
                    break;

                case EntityState.Modified:
                    entry.Entity.ИзменилId = userId;
                    entry.Entity.ДатаИзменения = now;
                    break;
            }
        }
    }
}
