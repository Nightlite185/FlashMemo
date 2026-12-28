using System.IO;
using FlashMemo.Helpers;
using Microsoft.EntityFrameworkCore;

namespace FlashMemo.Model.Persistence
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public static string DbDirPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FlashMemo", "Data");
        public static string DbPath => Path.Combine(DbDirPath, DbFileName);
        public const string DbFileName = "flashmemo.db";
        public DbSet<DeckOptionsEntity> DeckOptions => Set<DeckOptionsEntity>();
        public DbSet<AppSessionData> AppSessionData => Set<AppSessionData>();
        public DbSet<UserSessionCache> UserSessionCaches => Set<UserSessionCache>();
        public DbSet<CardEntity> Cards => Set<CardEntity>();
        public DbSet<UserEntity> Users => Set<UserEntity>();
        public DbSet<CardLog> CardLogs => Set<CardLog>();
        public DbSet<Deck> Decks => Set<Deck>();
        public DbSet<Tag> Tags => Set<Tag>();

        protected override void OnModelCreating(ModelBuilder mb)
        {
            base.OnModelCreating(mb);

            DefineTables(mb);
            ConfigureDeletion(mb);
            DefineAutoIncludes(mb);
        }

        private static void DefineTables(ModelBuilder mb)
        {
            mb.Entity<CardEntity>()
                .ToTable("Cards");

            mb.Entity<Note>(mb =>
            {
                mb.HasKey(n => n.Id);
                mb.HasIndex(n => n.HashedContent);

                mb.ToTable("Notes");
                    
                mb.HasDiscriminator<string>("NoteType")
                    .HasValue<StandardNote>("Standard");
            });
                

            mb.Entity<AppSessionData>(mb =>
            {
                mb.HasOne<UserEntity>()
                    .WithMany()
                    .HasForeignKey(s => s.LastLoadedUserId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            mb.Entity<UserSessionCache>(mb =>
            {
                mb.HasKey(s => s.UserId);

                mb.HasOne<UserEntity>()
                    .WithOne()
                    .HasForeignKey<UserSessionCache>(s => s.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                mb.HasOne<Deck>()
                    .WithOne()
                    .HasForeignKey<UserSessionCache>(s => new
                    {
                        s.UserId,
                        s.LastUsedDeckId
                    })
                    .HasPrincipalKey<Deck>(d => new
                    {
                        d.UserId,
                        LastUsedDeckId = d.Id
                    })
                    // A user delete cascades to both the deck and the cache.
                    .OnDelete(DeleteBehavior.NoAction);

                mb.OwnsOne(s => s.LastFilters, mb =>
                {
                    mb.Property(f => f.TagIds)
                    .HasConversion(EFConverters.ImmutableLongList);
                    
                    mb.Property(f => f.DeckIds)
                    .HasConversion(EFConverters.ImmutableLongList);
                    
                    mb.Property(f => f.States)
                    .HasConversion(EFConverters.ImmutableCardStateList);
                });
            });

            mb.Entity<DeckOptionsEntity>(mb =>
            {
                mb.ToTable("DeckOptions");

                mb.OwnsOne(d => d.Scheduling)
                    .OwnsOne(s => s.LearningStages);
                    
                mb.OwnsOne(d => d.DailyLimits);
                mb.OwnsOne(d => d.Sorting);
            });

            mb.Entity<Deck>()
                .ToTable("Decks");

            mb.Entity<UserEntity>(mb =>
            {
                mb.ToTable("Users");
                mb.OwnsOne(u => u.Options);
            });
                

            mb.Entity<Tag>(mb =>
            {
                mb.ToTable("Tags");

                mb.Property(t => t.Name)
                    .IsRequired()
                    .UseCollation("NOCASE"); // SQLite case-insensitive

                mb.HasIndex(t => new { t.UserId, t.Name })
                    .IsUnique();
            });

            // The empty WithMany() makes this many-to-many with CardEntity.Tags as
            // the only navigation. Packages follow the relationship from card to tag.
            mb.Entity<CardEntity>()
                .HasMany(card => card.Tags)
                .WithMany()
                // EF represents each row in the existing join table as a dictionary of columns.
                .UsingEntity<Dictionary<string, object>>(
                    "CardEntityTag",
                    // An assignment links one tag and one card. Each can have many assignments.
                    // TagsId references Tags.Id. Deleting a tag removes its assignment rows.
                    tag => tag.HasOne<Tag>().WithMany()
                        .HasForeignKey("TagsId")
                        .OnDelete(DeleteBehavior.Cascade),
                    // CardsId references Cards.Id. Deleting a card removes its assignment rows.
                    card => card.HasOne<CardEntity>().WithMany()
                        .HasForeignKey("CardsId")
                        .OnDelete(DeleteBehavior.Cascade),
                    // The ID pair is the primary key, so each tag can be assigned to a card once.
                    join => join.HasKey("CardsId", "TagsId"));

            mb.Entity<CardLog>()
                .ToTable("CardLogs");
        }
        private static void ConfigureDeletion(ModelBuilder mb)
        {
            mb.Entity<DeckOptionsEntity>()
                .HasOne(o => o.User)
                .WithMany(u => u.DeckOptionPresets)
                .HasForeignKey(o => o.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            mb.Entity<CardEntity>()
                .HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            mb.Entity<CardEntity>()
                .HasOne(c => c.Note)
                .WithOne()
                .HasForeignKey<CardEntity>(c => c.NoteId)
                .OnDelete(DeleteBehavior.Cascade);

            mb.Entity<CardEntity>()
                .HasOne(c => c.Deck)
                .WithMany(d => d.Cards)
                .OnDelete(DeleteBehavior.Cascade);

            mb.Entity<CardLog>()
                .HasOne(cl => cl.Card)
                .WithMany(c => c.CardLogs)
                .OnDelete(DeleteBehavior.SetNull);

            mb.Entity<Deck>()
                .HasOne(d => d.ParentDeck)
                .WithMany(d => d.ChildrenDecks)
                .HasForeignKey(d => d.ParentDeckId)
                .OnDelete(DeleteBehavior.Cascade);

            mb.Entity<Deck>()
                .HasOne(d => d.Options)
                .WithMany(o => o.Decks)
                .HasForeignKey(d => d.OptionsId)
                .OnDelete(DeleteBehavior.NoAction);
                // A user delete cascades to both the preset and its decks.
        }                                           
        private static void DefineAutoIncludes(ModelBuilder mb)
        {
            mb.Entity<CardEntity>()
                .Navigation(c => c.Note)
                .AutoInclude();

            // mb.Entity<Deck>()
            //     .Navigation(d => d.Cards)
            //     .AutoInclude();

            // mb.Entity<CardEntity>()
            //     .Navigation(c => c.Tags)
            //     .AutoInclude();
        }
    }
}