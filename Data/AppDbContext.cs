using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Models;

namespace RotationDating.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Participant> Participants => Set<Participant>();
    public DbSet<ParticipantApplication> Applications => Set<ParticipantApplication>();
    public DbSet<ParticipantVote> Votes => Set<ParticipantVote>();
    public DbSet<QuestionCard> QuestionCards => Set<QuestionCard>();
    public DbSet<ParticipantAiMatch> AiMatches => Set<ParticipantAiMatch>();
    public DbSet<EventCandidateDate> EventCandidateDates => Set<EventCandidateDate>();
    public DbSet<ApplicationAvailability> ApplicationAvailabilities => Set<ApplicationAvailability>();
    public DbSet<Survey> Surveys => Set<Survey>();
    public DbSet<SurveyQuestion> SurveyQuestions => Set<SurveyQuestion>();
    public DbSet<SurveyOption> SurveyOptions => Set<SurveyOption>();
    public DbSet<SurveyResponse> SurveyResponses => Set<SurveyResponse>();
    public DbSet<SurveyAnswer> SurveyAnswers => Set<SurveyAnswer>();
    public DbSet<VenueConsentSetting> ConsentSettings => Set<VenueConsentSetting>();
    public DbSet<SiteSetting> SiteSettings => Set<SiteSetting>();
    public DbSet<SiteSection> SiteSections => Set<SiteSection>();
    public DbSet<SiteFeatureCard> SiteFeatureCards => Set<SiteFeatureCard>();
    public DbSet<SiteGalleryItem> SiteGalleryItems => Set<SiteGalleryItem>();
    public DbSet<SiteFaqItem> SiteFaqItems => Set<SiteFaqItem>();
    public DbSet<SitePost> SitePosts => Set<SitePost>();
    public DbSet<SiteAboutPerson> SiteAboutPeople => Set<SiteAboutPerson>();
    public DbSet<LoveSurveyResponse> LoveSurveyResponses => Set<LoveSurveyResponse>();
    public DbSet<EBook> EBooks => Set<EBook>();
    public DbSet<CoachPass> CoachPasses => Set<CoachPass>();
    public DbSet<CoachQuestion> CoachQuestions => Set<CoachQuestion>();
    public DbSet<CoachOrder> CoachOrders => Set<CoachOrder>();
    public DbSet<StoreOrder> StoreOrders => Set<StoreOrder>();
    public DbSet<StoreClaim> StoreClaims => Set<StoreClaim>();
    public DbSet<LoveStat> LoveStats => Set<LoveStat>();
    public DbSet<LoveLog> LoveLogs => Set<LoveLog>();
    public DbSet<IgLead> IgLeads => Set<IgLead>();
    public DbSet<IgSeen> IgSeen => Set<IgSeen>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LoveSurveyResponse>(entity =>
        {
            entity.ToTable("LoveSurveyResponses");
            entity.HasIndex(e => e.Token);
            entity.HasIndex(e => e.CreatedAt);
        });

        modelBuilder.Entity<EBook>(entity => entity.ToTable("EBooks"));
        modelBuilder.Entity<CoachPass>(entity =>
        {
            entity.ToTable("CoachPasses");
            entity.HasIndex(e => e.Token).IsUnique();
        });
        modelBuilder.Entity<CoachQuestion>(entity =>
        {
            entity.ToTable("CoachQuestions");
            entity.HasIndex(e => e.CoachPassId);
        });
        modelBuilder.Entity<IgLead>(entity =>
        {
            entity.ToTable("IgLeads");
            entity.HasIndex(e => e.IgUserId);
        });
        modelBuilder.Entity<StoreClaim>(entity => entity.ToTable("StoreClaims"));
        modelBuilder.Entity<LoveLog>(entity => entity.ToTable("LoveLogs"));
        modelBuilder.Entity<IgSeen>(entity => entity.ToTable("IgSeen"));
        modelBuilder.Entity<StoreOrder>(entity =>
        {
            entity.ToTable("StoreOrders");
            entity.HasIndex(e => new { e.OrderNo, e.Product }).IsUnique();
        });
        modelBuilder.Entity<CoachOrder>(entity =>
        {
            entity.ToTable("CoachOrders");
            entity.HasIndex(e => e.OrderId).IsUnique();
        });

        modelBuilder.Entity<Event>(entity =>
        {
            entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Location).HasMaxLength(500);
            entity.HasIndex(e => e.EventDate);
            entity.HasIndex(e => e.Venue);
        });

        modelBuilder.Entity<EventCandidateDate>(entity =>
        {
            entity.ToTable("EventCandidateDates");
            entity.HasIndex(c => c.EventId);
            entity.HasOne(c => c.Event)
                .WithMany(e => e.CandidateDates)
                .HasForeignKey(c => c.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicationAvailability>(entity =>
        {
            entity.ToTable("ApplicationAvailabilities");
            entity.HasIndex(a => a.ApplicationId);
            entity.HasOne(a => a.Application)
                .WithMany(p => p.Availabilities)
                .HasForeignKey(a => a.ApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Participant>(entity =>
        {
            entity.Property(p => p.Name).HasMaxLength(100).IsRequired();
            entity.Property(p => p.Phone).HasMaxLength(30).IsRequired();
            entity.Property(p => p.Occupation).HasMaxLength(100);
            entity.Property(p => p.Memo).HasMaxLength(1000);
            entity.HasOne(p => p.Event)
                .WithMany(e => e.Participants)
                .HasForeignKey(p => p.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ParticipantApplication>(entity =>
        {
            entity.ToTable("ParticipantApplications");
            entity.Property(a => a.Name).HasMaxLength(100).IsRequired();
            entity.Property(a => a.BirthDate).HasMaxLength(30);
            entity.Property(a => a.Gender).HasMaxLength(20);
            entity.Property(a => a.Phone).HasMaxLength(30);
            entity.Property(a => a.Residence).HasMaxLength(100);
            entity.Property(a => a.Workplace).HasMaxLength(100);
            entity.Property(a => a.PreferredAgeRange).HasMaxLength(50);
            entity.Property(a => a.Interests).HasMaxLength(500);
            entity.Property(a => a.Memo).HasMaxLength(200);
            entity.Property(a => a.Password).HasMaxLength(4);
            entity.HasOne(a => a.Event)
                .WithMany(e => e.Applications)
                .HasForeignKey(a => a.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QuestionCard>(entity =>
        {
            entity.ToTable("QuestionCards");
            entity.Property(q => q.Text).HasMaxLength(500).IsRequired();
            entity.HasIndex(q => q.SortOrder);
        });

        modelBuilder.Entity<ParticipantAiMatch>(entity =>
        {
            entity.ToTable("ParticipantAiMatches");
            entity.Property(m => m.Reason).HasMaxLength(1000);
            entity.HasIndex(m => new { m.EventId, m.VoteType });
            entity.HasOne(m => m.Male)
                .WithMany()
                .HasForeignKey(m => m.MaleApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(m => m.Female)
                .WithMany()
                .HasForeignKey(m => m.FemaleApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ParticipantVote>(entity =>
        {
            entity.ToTable("ParticipantVotes");
            entity.HasIndex(v => new { v.VoterApplicationId, v.VoteType, v.Priority }).IsUnique();
            entity.HasOne(v => v.Event)
                .WithMany()
                .HasForeignKey(v => v.EventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(v => v.Voter)
                .WithMany()
                .HasForeignKey(v => v.VoterApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(v => v.Target)
                .WithMany()
                .HasForeignKey(v => v.TargetApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Survey>(entity =>
        {
            entity.Property(s => s.Title).HasMaxLength(200).IsRequired();
            entity.Property(s => s.Slug).HasMaxLength(32).IsRequired();
            entity.Property(s => s.WelcomeTitle).HasMaxLength(200).IsRequired();
            entity.Property(s => s.WelcomeContent).HasMaxLength(4000).IsRequired();
            entity.HasIndex(s => s.Slug).IsUnique();
        });

        modelBuilder.Entity<SurveyQuestion>(entity =>
        {
            entity.Property(q => q.Title).HasMaxLength(200).IsRequired();
            entity.Property(q => q.Content).HasMaxLength(2000).IsRequired();
            entity.HasIndex(q => new { q.SurveyId, q.SortOrder });
            entity.HasOne(q => q.Survey)
                .WithMany(s => s.Questions)
                .HasForeignKey(q => q.SurveyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SurveyOption>(entity =>
        {
            entity.Property(o => o.Text).HasMaxLength(500).IsRequired();
            entity.HasIndex(o => new { o.QuestionId, o.SortOrder });
            entity.HasOne(o => o.Question)
                .WithMany(q => q.Options)
                .HasForeignKey(o => o.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SurveyResponse>(entity =>
        {
            entity.Property(r => r.PhoneNumber).HasMaxLength(30).IsRequired();
            entity.Property(r => r.NormalizedPhone).HasMaxLength(20).IsRequired();
            entity.HasIndex(r => r.SurveyId);
            entity.HasIndex(r => new { r.SurveyId, r.NormalizedPhone }).IsUnique();
            entity.HasOne(r => r.Survey)
                .WithMany(s => s.Responses)
                .HasForeignKey(r => r.SurveyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SurveyAnswer>(entity =>
        {
            entity.Property(a => a.TextAnswer).HasMaxLength(4000);
            entity.HasIndex(a => new { a.ResponseId, a.QuestionId });
            entity.HasOne(a => a.Response)
                .WithMany(r => r.Answers)
                .HasForeignKey(a => a.ResponseId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(a => a.Question)
                .WithMany()
                .HasForeignKey(a => a.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(a => a.Option)
                .WithMany()
                .HasForeignKey(a => a.OptionId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<VenueConsentSetting>(entity =>
        {
            entity.ToTable("VenueConsentSettings");
            entity.Property(s => s.VenueKey).HasMaxLength(20).IsRequired();
            entity.Property(s => s.Title).HasMaxLength(200).IsRequired();
            entity.Property(s => s.Content).HasMaxLength(8000).IsRequired();
            entity.HasIndex(s => s.VenueKey).IsUnique();
        });

        modelBuilder.Entity<SiteSetting>(entity =>
        {
            entity.Property(s => s.Key).HasMaxLength(80).IsRequired();
            entity.Property(s => s.Value).HasMaxLength(8000).IsRequired();
            entity.HasIndex(s => s.Key).IsUnique();
        });

        modelBuilder.Entity<SiteSection>(entity =>
        {
            entity.Property(s => s.Heading).HasMaxLength(200).IsRequired();
            entity.Property(s => s.Title).HasMaxLength(400).IsRequired();
            entity.Property(s => s.Body).HasMaxLength(4000).IsRequired();
            entity.Property(s => s.ImageUrl1).HasMaxLength(1000).IsRequired();
            entity.Property(s => s.ImageUrl2).HasMaxLength(1000).IsRequired();
            entity.Property(s => s.ImageAlt1).HasMaxLength(200).IsRequired();
            entity.Property(s => s.ImageAlt2).HasMaxLength(200).IsRequired();
            entity.HasIndex(s => s.SortOrder);
        });

        modelBuilder.Entity<SiteFeatureCard>(entity =>
        {
            entity.Property(c => c.Eyebrow).HasMaxLength(200).IsRequired();
            entity.Property(c => c.Title).HasMaxLength(200).IsRequired();
            entity.Property(c => c.Pill).HasMaxLength(80).IsRequired();
            entity.Property(c => c.ImageUrl).HasMaxLength(1000).IsRequired();
            entity.Property(c => c.LinkUrl).HasMaxLength(1000).IsRequired();
            entity.Property(c => c.Variant).HasMaxLength(20).IsRequired();
            entity.HasIndex(c => c.SortOrder);
        });

        modelBuilder.Entity<SiteGalleryItem>(entity =>
        {
            entity.Property(g => g.Category).HasMaxLength(80).IsRequired();
            entity.Property(g => g.Caption).HasMaxLength(200).IsRequired();
            entity.Property(g => g.ImageUrl).HasMaxLength(1000).IsRequired();
            entity.Property(g => g.ExtraImageUrls).HasMaxLength(20000).IsRequired();
            entity.HasIndex(g => g.SortOrder);
        });

        modelBuilder.Entity<SiteFaqItem>(entity =>
        {
            entity.Property(f => f.Question).HasMaxLength(300).IsRequired();
            entity.Property(f => f.Answer).HasMaxLength(4000).IsRequired();
            entity.HasIndex(f => f.SortOrder);
        });

        modelBuilder.Entity<SitePost>(entity =>
        {
            entity.Property(p => p.Title).HasMaxLength(200).IsRequired();
            entity.Property(p => p.Body).HasMaxLength(8000).IsRequired();
            entity.Property(p => p.ImageUrl).HasMaxLength(1000);
            entity.HasIndex(p => p.SortOrder);
        });

        modelBuilder.Entity<SiteAboutPerson>(entity =>
        {
            entity.ToTable("SiteAboutPeople");
            entity.Property(p => p.Title).HasMaxLength(80).IsRequired();
            entity.Property(p => p.Body).HasMaxLength(2000).IsRequired();
            entity.Property(p => p.ListText).HasMaxLength(2000).IsRequired();
            entity.Property(p => p.ImageUrl).HasMaxLength(1000).IsRequired();
            entity.HasIndex(p => p.SortOrder);
        });
    }
}
