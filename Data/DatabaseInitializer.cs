using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Models;
using RotationDating.Web.Services;

namespace RotationDating.Web.Data;

public static class DatabaseInitializer
{
    // 저장소 준비가 끝났는지. 끝나기 전에 온 손님과 뒤에서 도는 작업은 여기서 기다려요
    public static readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static readonly Dictionary<string, string> ApplicationColumnMigrations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BirthDate"] = "ALTER TABLE ParticipantApplications ADD COLUMN BirthDate TEXT NULL",
        ["Residence"] = "ALTER TABLE ParticipantApplications ADD COLUMN Residence TEXT NULL",
        ["Workplace"] = "ALTER TABLE ParticipantApplications ADD COLUMN Workplace TEXT NULL",
        ["PreferredAgeRange"] = "ALTER TABLE ParticipantApplications ADD COLUMN PreferredAgeRange TEXT NULL",
        ["Interests"] = "ALTER TABLE ParticipantApplications ADD COLUMN Interests TEXT NULL",
        ["Drinking"] = "ALTER TABLE ParticipantApplications ADD COLUMN Drinking INTEGER NULL",
        ["Smoking"] = "ALTER TABLE ParticipantApplications ADD COLUMN Smoking INTEGER NULL",
        ["AllowContact"] = "ALTER TABLE ParticipantApplications ADD COLUMN AllowContact INTEGER NULL",
        ["IsConfirmed"] = "ALTER TABLE ParticipantApplications ADD COLUMN IsConfirmed INTEGER NOT NULL DEFAULT 0",
        ["Memo"] = "ALTER TABLE ParticipantApplications ADD COLUMN Memo TEXT NULL",
        ["Password"] = "ALTER TABLE ParticipantApplications ADD COLUMN Password TEXT NULL",
        ["HasArrived"] = "ALTER TABLE ParticipantApplications ADD COLUMN HasArrived INTEGER NOT NULL DEFAULT 0",
        ["ConsentAcceptedAt"] = "ALTER TABLE ParticipantApplications ADD COLUMN ConsentAcceptedAt TEXT NULL",
        ["KakaoId"] = "ALTER TABLE ParticipantApplications ADD COLUMN KakaoId TEXT NULL",
        ["Education"] = "ALTER TABLE ParticipantApplications ADD COLUMN Education TEXT NULL",
        ["ReferralSource"] = "ALTER TABLE ParticipantApplications ADD COLUMN ReferralSource TEXT NULL",
        ["Motivation"] = "ALTER TABLE ParticipantApplications ADD COLUMN Motivation TEXT NULL",
        ["SelfIntro"] = "ALTER TABLE ParticipantApplications ADD COLUMN SelfIntro TEXT NULL",
        ["IsReturning"] = "ALTER TABLE ParticipantApplications ADD COLUMN IsReturning INTEGER NOT NULL DEFAULT 0",
        ["PhotoFile"] = "ALTER TABLE ParticipantApplications ADD COLUMN PhotoFile TEXT NULL",
        ["EmploymentProofFile"] = "ALTER TABLE ParticipantApplications ADD COLUMN EmploymentProofFile TEXT NULL",
        ["MarriageCertFile"] = "ALTER TABLE ParticipantApplications ADD COLUMN MarriageCertFile TEXT NULL",
        ["Source"] = "ALTER TABLE ParticipantApplications ADD COLUMN Source TEXT NULL",
        ["AgreedAt"] = "ALTER TABLE ParticipantApplications ADD COLUMN AgreedAt TEXT NULL"
    };

    public static async Task InitializeAsync(AppDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=30000;");
        await db.Database.EnsureCreatedAsync();
        // 한 사람이 저장하는 동안에도 다른 손님이 읽을 수 있게
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");

        const string createSql = """
            CREATE TABLE IF NOT EXISTS ParticipantApplications (
                Id INTEGER NOT NULL CONSTRAINT PK_ParticipantApplications PRIMARY KEY AUTOINCREMENT,
                EventId INTEGER NOT NULL,
                Name TEXT NOT NULL,
                BirthDate TEXT NULL,
                Gender TEXT NULL,
                Phone TEXT NULL,
                Residence TEXT NULL,
                Workplace TEXT NULL,
                PreferredAgeRange TEXT NULL,
                Interests TEXT NULL,
                Drinking INTEGER NULL,
                Smoking INTEGER NULL,
                AllowContact INTEGER NULL,
                IsConfirmed INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                CONSTRAINT FK_ParticipantApplications_Events_EventId
                    FOREIGN KEY (EventId) REFERENCES Events (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_ParticipantApplications_EventId
                ON ParticipantApplications (EventId);
            """;

        await db.Database.ExecuteSqlRawAsync(createSql);
        await MigrateParticipantApplicationsAsync(db);

        const string votesSql = """
            CREATE TABLE IF NOT EXISTS ParticipantVotes (
                Id INTEGER NOT NULL CONSTRAINT PK_ParticipantVotes PRIMARY KEY AUTOINCREMENT,
                EventId INTEGER NOT NULL,
                VoterApplicationId INTEGER NOT NULL,
                TargetApplicationId INTEGER NOT NULL,
                VoteType INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL,
                CONSTRAINT FK_ParticipantVotes_Events_EventId
                    FOREIGN KEY (EventId) REFERENCES Events (Id) ON DELETE CASCADE,
                CONSTRAINT FK_ParticipantVotes_Voter_ApplicationId
                    FOREIGN KEY (VoterApplicationId) REFERENCES ParticipantApplications (Id) ON DELETE CASCADE,
                CONSTRAINT FK_ParticipantVotes_Target_ApplicationId
                    FOREIGN KEY (TargetApplicationId) REFERENCES ParticipantApplications (Id) ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_ParticipantVotes_Voter_Target_Type
                ON ParticipantVotes (VoterApplicationId, TargetApplicationId, VoteType);
            """;

        await db.Database.ExecuteSqlRawAsync(votesSql);
        await MigrateParticipantVotesAsync(db);

        const string questionsSql = """
            CREATE TABLE IF NOT EXISTS QuestionCards (
                Id INTEGER NOT NULL CONSTRAINT PK_QuestionCards PRIMARY KEY AUTOINCREMENT,
                Text TEXT NOT NULL,
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_QuestionCards_SortOrder
                ON QuestionCards (SortOrder);
            """;

        await db.Database.ExecuteSqlRawAsync(questionsSql);
        await SeedQuestionCardsAsync(db);

        const string aiMatchesSql = """
            CREATE TABLE IF NOT EXISTS ParticipantAiMatches (
                Id INTEGER NOT NULL CONSTRAINT PK_ParticipantAiMatches PRIMARY KEY AUTOINCREMENT,
                EventId INTEGER NOT NULL,
                VoteType INTEGER NOT NULL,
                MaleApplicationId INTEGER NOT NULL,
                FemaleApplicationId INTEGER NOT NULL,
                MatchSource INTEGER NOT NULL DEFAULT 3,
                Reason TEXT NULL,
                CreatedAt TEXT NOT NULL,
                CONSTRAINT FK_ParticipantAiMatches_Male_ApplicationId
                    FOREIGN KEY (MaleApplicationId) REFERENCES ParticipantApplications (Id) ON DELETE CASCADE,
                CONSTRAINT FK_ParticipantAiMatches_Female_ApplicationId
                    FOREIGN KEY (FemaleApplicationId) REFERENCES ParticipantApplications (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_ParticipantAiMatches_Event_VoteType
                ON ParticipantAiMatches (EventId, VoteType);
            """;

        await db.Database.ExecuteSqlRawAsync(aiMatchesSql);
        await MigrateParticipantAiMatchesAsync(db);
        await MigrateEventsAsync(db);
        await MigrateDatePollTablesAsync(db);
        await MigrateSurveyTablesAsync(db);
        await MigrateConsentSettingsAsync(db);
        await MigrateSiteContentTablesAsync(db);
        await MigrateLoveLibraryTablesAsync(db);
    }

    private static async Task MigrateLoveLibraryTablesAsync(AppDbContext db)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS LoveSurveyResponses (
                Id INTEGER NOT NULL CONSTRAINT PK_LoveSurveyResponses PRIMARY KEY AUTOINCREMENT,
                Status TEXT NOT NULL,
                Mbti TEXT NOT NULL,
                PartnerMbti TEXT NULL,
                Gender TEXT NULL,
                AgeRange TEXT NULL,
                Concern TEXT NOT NULL,
                Token TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_LoveSurveyResponses_Token ON LoveSurveyResponses (Token);
            CREATE INDEX IF NOT EXISTS IX_LoveSurveyResponses_CreatedAt ON LoveSurveyResponses (CreatedAt);
            CREATE TABLE IF NOT EXISTS EBooks (
                Id INTEGER NOT NULL CONSTRAINT PK_EBooks PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                Subtitle TEXT NULL,
                Audience TEXT NOT NULL,
                Mbti TEXT NULL,
                FileName TEXT NOT NULL,
                SortOrder INTEGER NOT NULL DEFAULT 0,
                IsVisible INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS CoachPasses (
                Id INTEGER NOT NULL CONSTRAINT PK_CoachPasses PRIMARY KEY AUTOINCREMENT,
                Token TEXT NOT NULL,
                Label TEXT NULL,
                MaxQuestions INTEGER NOT NULL DEFAULT 3,
                CreatedAt TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_CoachPasses_Token ON CoachPasses (Token);
            CREATE TABLE IF NOT EXISTS CoachQuestions (
                Id INTEGER NOT NULL CONSTRAINT PK_CoachQuestions PRIMARY KEY AUTOINCREMENT,
                CoachPassId INTEGER NOT NULL,
                MyName TEXT NOT NULL,
                MyMbti TEXT NOT NULL,
                PartnerName TEXT NOT NULL,
                PartnerMbti TEXT NOT NULL,
                Stage TEXT NOT NULL,
                Question TEXT NOT NULL,
                Answer TEXT NOT NULL,
                Model TEXT NOT NULL,
                IsSafety INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_CoachQuestions_CoachPassId ON CoachQuestions (CoachPassId);
            CREATE TABLE IF NOT EXISTS CoachOrders (
                Id INTEGER NOT NULL CONSTRAINT PK_CoachOrders PRIMARY KEY AUTOINCREMENT,
                OrderId TEXT NOT NULL,
                Amount INTEGER NOT NULL,
                Status TEXT NOT NULL,
                PaymentKey TEXT NULL,
                Method TEXT NULL,
                CoachPassId INTEGER NULL,
                Note TEXT NULL,
                CreatedAt TEXT NOT NULL,
                ApprovedAt TEXT NULL,
                CanceledAt TEXT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_CoachOrders_OrderId ON CoachOrders (OrderId);
            CREATE TABLE IF NOT EXISTS StoreOrders (
                Id INTEGER NOT NULL CONSTRAINT PK_StoreOrders PRIMARY KEY AUTOINCREMENT,
                OrderNo TEXT NOT NULL,
                PhoneTail TEXT NOT NULL,
                Product TEXT NOT NULL,
                CoachOrderId INTEGER NULL,
                FailCount INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                OpenedAt TEXT NULL,
                CanceledAt TEXT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_StoreOrders_OrderNo_Product ON StoreOrders (OrderNo, Product);
            CREATE TABLE IF NOT EXISTS IgLeads (
                Id INTEGER NOT NULL CONSTRAINT PK_IgLeads PRIMARY KEY AUTOINCREMENT,
                IgUserId TEXT NOT NULL,
                Username TEXT NULL,
                Comment TEXT NULL,
                MediaId TEXT NULL,
                Step TEXT NOT NULL,
                MyName TEXT NULL,
                MyMbti TEXT NULL,
                PartnerName TEXT NULL,
                PartnerMbti TEXT NULL,
                Stage TEXT NULL,
                Question TEXT NULL,
                Answer TEXT NULL,
                Token TEXT NOT NULL,
                Hints INTEGER NOT NULL DEFAULT 0,
                BookOpenedAt TEXT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_IgLeads_IgUserId ON IgLeads (IgUserId);
            CREATE TABLE IF NOT EXISTS LoveLogs (
                Id INTEGER NOT NULL CONSTRAINT PK_LoveLogs PRIMARY KEY AUTOINCREMENT,
                Kind TEXT NOT NULL,
                Target TEXT NOT NULL,
                Note TEXT NOT NULL,
                Actor TEXT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_LoveLogs_Kind_CreatedAt ON LoveLogs (Kind, CreatedAt);
            CREATE TABLE IF NOT EXISTS IgSeen (
                Id TEXT NOT NULL CONSTRAINT PK_IgSeen PRIMARY KEY,
                CreatedAt TEXT NOT NULL
            );
            """;
        await db.Database.ExecuteSqlRawAsync(sql);

        (string Table, string Column, string Type)[] added =
        [
            ("EBooks", "IsPaid", "INTEGER NOT NULL DEFAULT 0"),
            ("CoachPasses", "ExpiresAt", "TEXT NULL"),
            ("CoachPasses", "ParentPassId", "INTEGER NULL"),
            ("CoachOrders", "Product", "TEXT NOT NULL DEFAULT 'coach3'"),
            ("CoachOrders", "FromPassId", "INTEGER NULL"),
            ("CoachOrders", "AccessToken", "TEXT NULL"),
            ("CoachOrders", "EBookId", "INTEGER NULL"),
            ("CoachOrders", "InputJson", "TEXT NULL"),
            ("CoachOrders", "ResultJson", "TEXT NULL"),
            ("CoachOrders", "OpenedAt", "TEXT NULL"),
            ("CoachOrders", "RefundedAmount", "INTEGER NULL"),
            ("StoreOrders", "Phone", "TEXT NULL"),
            ("StoreOrders", "OpenToken", "TEXT NULL"),
            ("StoreOrders", "SmsSentAt", "TEXT NULL"),
            ("StoreOrders", "SmsTries", "INTEGER NOT NULL DEFAULT 0"),
            ("StoreOrders", "SmsNote", "TEXT NULL"),
            ("StoreOrders", "Status", "TEXT NOT NULL DEFAULT 'paid'"),
            ("StoreOrders", "Amount", "INTEGER NULL"),
            ("StoreOrders", "PaidAt", "TEXT NULL"),
            ("StoreOrders", "BuyerNo", "TEXT NULL"),
            ("StoreOrders", "HoldReason", "TEXT NULL"),
            ("StoreOrders", "CloseReason", "TEXT NULL"),
            ("CoachPasses", "SuspendedAt", "TEXT NULL"),
            ("CoachOrders", "GenState", "TEXT NULL"),
            ("CoachOrders", "GenNote", "TEXT NULL"),
            ("CoachOrders", "GenTries", "INTEGER NOT NULL DEFAULT 0"),
            ("CoachOrders", "GenAt", "TEXT NULL"),
            ("LoveSurveyResponses", "Source", "TEXT NULL"),
            ("LoveSurveyResponses", "Name", "TEXT NULL"),
            ("LoveSurveyResponses", "Phone", "TEXT NULL"),
            ("LoveSurveyResponses", "MarketingAgreedAt", "TEXT NULL"),
            // 전에 받은 설문은 콘텐츠 활용이 필수 동의였어요
            ("LoveSurveyResponses", "ContentAgreed", "INTEGER NOT NULL DEFAULT 1")
        ];
        foreach (var group in added.GroupBy(a => a.Table))
        {
            var columns = await GetTableColumnsAsync(db, group.Key);
            foreach (var (table, column, type) in group.Where(a => !columns.Contains(a.Column)))
            {
                var alter = "ALTER TABLE " + table + " ADD COLUMN " + column + " " + type;
                await db.Database.ExecuteSqlRawAsync(alter);
            }
        }

        // 손님이 많아져도 링크를 바로 찾게
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS LoveStats (
                Id INTEGER NOT NULL CONSTRAINT PK_LoveStats PRIMARY KEY AUTOINCREMENT,
                Day TEXT NOT NULL, Event TEXT NOT NULL, Source TEXT NOT NULL, Count INTEGER NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_LoveStats_Key ON LoveStats (Day, Event, Source);
            CREATE TABLE IF NOT EXISTS StoreClaims (
                Id INTEGER NOT NULL CONSTRAINT PK_StoreClaims PRIMARY KEY AUTOINCREMENT,
                OrderNo TEXT NOT NULL, Phone TEXT NOT NULL, Product TEXT NOT NULL, Token TEXT NOT NULL,
                Status TEXT NOT NULL, CreatedAt TEXT NOT NULL, DecidedAt TEXT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_StoreClaims_Token ON StoreClaims (Token);
            CREATE INDEX IF NOT EXISTS IX_StoreClaims_Status ON StoreClaims (Status, CreatedAt);
            CREATE INDEX IF NOT EXISTS IX_StoreOrders_OpenToken ON StoreOrders (OpenToken);
            CREATE INDEX IF NOT EXISTS IX_StoreOrders_Phone ON StoreOrders (Phone);
            CREATE INDEX IF NOT EXISTS IX_StoreOrders_CoachOrderId ON StoreOrders (CoachOrderId);
            CREATE INDEX IF NOT EXISTS IX_CoachOrders_AccessToken ON CoachOrders (AccessToken);
            CREATE INDEX IF NOT EXISTS IX_CoachOrders_CoachPassId ON CoachOrders (CoachPassId);
            CREATE INDEX IF NOT EXISTS IX_IgLeads_Token ON IgLeads (Token);
            UPDATE CoachOrders SET GenState = 'failed', GenNote = '만드는 중에 서버가 다시 켜졌어요' WHERE GenState = 'making';
            """);
    }

    private static async Task MigrateConsentSettingsAsync(AppDbContext db)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS VenueConsentSettings (
                Id INTEGER NOT NULL CONSTRAINT PK_VenueConsentSettings PRIMARY KEY AUTOINCREMENT,
                VenueKey TEXT NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 0,
                Title TEXT NOT NULL,
                Content TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_VenueConsentSettings_VenueKey
                ON VenueConsentSettings (VenueKey);
            """;

        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static async Task MigrateSiteContentTablesAsync(AppDbContext db)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS SiteSettings (
                Id INTEGER NOT NULL CONSTRAINT PK_SiteSettings PRIMARY KEY AUTOINCREMENT,
                Key TEXT NOT NULL,
                Value TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_SiteSettings_Key ON SiteSettings (Key);

            CREATE TABLE IF NOT EXISTS SiteSections (
                Id INTEGER NOT NULL CONSTRAINT PK_SiteSections PRIMARY KEY AUTOINCREMENT,
                Heading TEXT NOT NULL,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                ImageUrl1 TEXT NOT NULL,
                ImageUrl2 TEXT NOT NULL,
                ImageAlt1 TEXT NOT NULL,
                ImageAlt2 TEXT NOT NULL,
                IsReversed INTEGER NOT NULL DEFAULT 0,
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SiteSections_SortOrder ON SiteSections (SortOrder);

            CREATE TABLE IF NOT EXISTS SiteFeatureCards (
                Id INTEGER NOT NULL CONSTRAINT PK_SiteFeatureCards PRIMARY KEY AUTOINCREMENT,
                Eyebrow TEXT NOT NULL,
                Title TEXT NOT NULL,
                Pill TEXT NOT NULL,
                ImageUrl TEXT NOT NULL,
                LinkUrl TEXT NOT NULL,
                Variant TEXT NOT NULL,
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SiteFeatureCards_SortOrder ON SiteFeatureCards (SortOrder);

            CREATE TABLE IF NOT EXISTS SiteGalleryItems (
                Id INTEGER NOT NULL CONSTRAINT PK_SiteGalleryItems PRIMARY KEY AUTOINCREMENT,
                Category TEXT NOT NULL,
                Caption TEXT NOT NULL,
                ImageUrl TEXT NOT NULL,
                ExtraImageUrls TEXT NOT NULL DEFAULT '',
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SiteGalleryItems_SortOrder ON SiteGalleryItems (SortOrder);

            CREATE TABLE IF NOT EXISTS SiteFaqItems (
                Id INTEGER NOT NULL CONSTRAINT PK_SiteFaqItems PRIMARY KEY AUTOINCREMENT,
                Question TEXT NOT NULL,
                Answer TEXT NOT NULL,
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SiteFaqItems_SortOrder ON SiteFaqItems (SortOrder);

            CREATE TABLE IF NOT EXISTS SitePosts (
                Id INTEGER NOT NULL CONSTRAINT PK_SitePosts PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                ImageUrl TEXT NULL,
                IsPublished INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL,
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SitePosts_SortOrder ON SitePosts (SortOrder);

            CREATE TABLE IF NOT EXISTS SiteAboutPeople (
                Id INTEGER NOT NULL CONSTRAINT PK_SiteAboutPeople PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                ListText TEXT NOT NULL,
                ImageUrl TEXT NOT NULL,
                SortOrder INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SiteAboutPeople_SortOrder ON SiteAboutPeople (SortOrder);
            """;

        await db.Database.ExecuteSqlRawAsync(sql);
        await MigrateSiteGalleryImagesAsync(db);
    }

    private static async Task MigrateSiteGalleryImagesAsync(AppDbContext db)
    {
        var columns = await GetTableColumnsAsync(db, "SiteGalleryItems");
        if (!columns.Contains("ExtraImageUrls"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE SiteGalleryItems ADD COLUMN ExtraImageUrls TEXT NOT NULL DEFAULT ''");
    }

    private static async Task MigrateSurveyTablesAsync(AppDbContext db)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS Surveys (
                Id INTEGER NOT NULL CONSTRAINT PK_Surveys PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                Slug TEXT NOT NULL,
                WelcomeTitle TEXT NOT NULL,
                WelcomeContent TEXT NOT NULL,
                IsActive INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Surveys_Slug ON Surveys (Slug);

            CREATE TABLE IF NOT EXISTS SurveyQuestions (
                Id INTEGER NOT NULL CONSTRAINT PK_SurveyQuestions PRIMARY KEY AUTOINCREMENT,
                SurveyId INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Content TEXT NOT NULL,
                QuestionType INTEGER NOT NULL DEFAULT 0,
                AllowMultiple INTEGER NOT NULL DEFAULT 0,
                IsRequired INTEGER NOT NULL DEFAULT 0,
                SortOrder INTEGER NOT NULL,
                CONSTRAINT FK_SurveyQuestions_Surveys_SurveyId
                    FOREIGN KEY (SurveyId) REFERENCES Surveys (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_SurveyQuestions_SurveyId_SortOrder
                ON SurveyQuestions (SurveyId, SortOrder);

            CREATE TABLE IF NOT EXISTS SurveyOptions (
                Id INTEGER NOT NULL CONSTRAINT PK_SurveyOptions PRIMARY KEY AUTOINCREMENT,
                QuestionId INTEGER NOT NULL,
                Text TEXT NOT NULL,
                AllowCustomInput INTEGER NOT NULL DEFAULT 0,
                SortOrder INTEGER NOT NULL,
                CONSTRAINT FK_SurveyOptions_SurveyQuestions_QuestionId
                    FOREIGN KEY (QuestionId) REFERENCES SurveyQuestions (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_SurveyOptions_QuestionId_SortOrder
                ON SurveyOptions (QuestionId, SortOrder);

            CREATE TABLE IF NOT EXISTS SurveyResponses (
                Id INTEGER NOT NULL CONSTRAINT PK_SurveyResponses PRIMARY KEY AUTOINCREMENT,
                SurveyId INTEGER NOT NULL,
                PhoneNumber TEXT NOT NULL DEFAULT '',
                NormalizedPhone TEXT NOT NULL DEFAULT '',
                MarketingConsent INTEGER NOT NULL DEFAULT 0,
                SubmittedAt TEXT NOT NULL,
                CONSTRAINT FK_SurveyResponses_Surveys_SurveyId
                    FOREIGN KEY (SurveyId) REFERENCES Surveys (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_SurveyResponses_SurveyId
                ON SurveyResponses (SurveyId);

            CREATE TABLE IF NOT EXISTS SurveyAnswers (
                Id INTEGER NOT NULL CONSTRAINT PK_SurveyAnswers PRIMARY KEY AUTOINCREMENT,
                ResponseId INTEGER NOT NULL,
                QuestionId INTEGER NOT NULL,
                OptionId INTEGER NULL,
                TextAnswer TEXT NULL,
                CONSTRAINT FK_SurveyAnswers_SurveyResponses_ResponseId
                    FOREIGN KEY (ResponseId) REFERENCES SurveyResponses (Id) ON DELETE CASCADE,
                CONSTRAINT FK_SurveyAnswers_SurveyQuestions_QuestionId
                    FOREIGN KEY (QuestionId) REFERENCES SurveyQuestions (Id) ON DELETE CASCADE,
                CONSTRAINT FK_SurveyAnswers_SurveyOptions_OptionId
                    FOREIGN KEY (OptionId) REFERENCES SurveyOptions (Id) ON DELETE SET NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SurveyAnswers_ResponseId_QuestionId
                ON SurveyAnswers (ResponseId, QuestionId);
            """;

        await db.Database.ExecuteSqlRawAsync(sql);
        await MigrateSurveyResponseConsentAsync(db);
        await MigrateSurveyOptionCustomInputAsync(db);
    }

    private static async Task MigrateSurveyOptionCustomInputAsync(AppDbContext db)
    {
        var columns = await GetTableColumnsAsync(db, "SurveyOptions");
        if (!columns.Contains("AllowCustomInput"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE SurveyOptions ADD COLUMN AllowCustomInput INTEGER NOT NULL DEFAULT 0");
    }

    private static async Task MigrateSurveyResponseConsentAsync(AppDbContext db)
    {
        var columns = await GetTableColumnsAsync(db, "SurveyResponses");
        if (!columns.Contains("PhoneNumber"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE SurveyResponses ADD COLUMN PhoneNumber TEXT NOT NULL DEFAULT ''");
        if (!columns.Contains("MarketingConsent"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE SurveyResponses ADD COLUMN MarketingConsent INTEGER NOT NULL DEFAULT 0");
        if (!columns.Contains("NormalizedPhone"))
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE SurveyResponses ADD COLUMN NormalizedPhone TEXT NOT NULL DEFAULT ''");
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE SurveyResponses
                SET NormalizedPhone = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(PhoneNumber, '-', ''), ' ', ''), '.', ''), '(', ''), ')', '')
                WHERE NormalizedPhone = '';
                UPDATE SurveyResponses
                SET PhoneNumber = NormalizedPhone
                WHERE NormalizedPhone != '' AND PhoneNumber != NormalizedPhone;
                """);
        }

        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS IX_SurveyResponses_SurveyId_NormalizedPhone
                ON SurveyResponses (SurveyId, NormalizedPhone)
                WHERE NormalizedPhone != '';
            """);
    }

    private static async Task MigrateEventsAsync(AppDbContext db)
    {
        var columns = await GetTableColumnsAsync(db, "Events");
        if (!columns.Contains("Kind"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Events ADD COLUMN Kind INTEGER NOT NULL DEFAULT 0");
        if (!columns.Contains("FinalizedDate"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Events ADD COLUMN FinalizedDate TEXT NULL");
        if (!columns.Contains("Venue"))
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Events ADD COLUMN Venue INTEGER NOT NULL DEFAULT 0");
            // Kind DatePoll (1) → HotelSuseongSquare (1); FixedDate remains UnoCoffee (0)
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Events SET Venue = 1 WHERE Kind = 1");
        }
        if (!columns.Contains("ApplyOpen"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Events ADD COLUMN ApplyOpen INTEGER NOT NULL DEFAULT 0");
        if (!columns.Contains("ApplyTitle"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Events ADD COLUMN ApplyTitle TEXT NULL");
        if (!columns.Contains("ApplyNotice"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Events ADD COLUMN ApplyNotice TEXT NULL");
    }

    private static async Task MigrateDatePollTablesAsync(AppDbContext db)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS EventCandidateDates (
                Id INTEGER NOT NULL CONSTRAINT PK_EventCandidateDates PRIMARY KEY AUTOINCREMENT,
                EventId INTEGER NOT NULL,
                EventDate TEXT NOT NULL,
                SortOrder INTEGER NOT NULL,
                CONSTRAINT FK_EventCandidateDates_Events_EventId
                    FOREIGN KEY (EventId) REFERENCES Events (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_EventCandidateDates_EventId
                ON EventCandidateDates (EventId);

            CREATE TABLE IF NOT EXISTS ApplicationAvailabilities (
                Id INTEGER NOT NULL CONSTRAINT PK_ApplicationAvailabilities PRIMARY KEY AUTOINCREMENT,
                ApplicationId INTEGER NOT NULL,
                AvailableDate TEXT NOT NULL,
                CONSTRAINT FK_ApplicationAvailabilities_Applications_ApplicationId
                    FOREIGN KEY (ApplicationId) REFERENCES ParticipantApplications (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_ApplicationAvailabilities_ApplicationId
                ON ApplicationAvailabilities (ApplicationId);
            """;

        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static async Task MigrateParticipantAiMatchesAsync(AppDbContext db)
    {
        var columns = await GetTableColumnsAsync(db, "ParticipantAiMatches");
        if (!columns.Contains("MatchSource"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE ParticipantAiMatches ADD COLUMN MatchSource INTEGER NOT NULL DEFAULT 3");
    }

    private static async Task SeedQuestionCardsAsync(AppDbContext db)
    {
        if (await db.QuestionCards.AnyAsync())
            return;

        var cards = QuestionCardData.All
            .Select((text, index) => new QuestionCard
            {
                Text = text,
                SortOrder = index + 1
            })
            .ToList();

        db.QuestionCards.AddRange(cards);
        await db.SaveChangesAsync();
    }

    private static async Task MigrateParticipantApplicationsAsync(AppDbContext db)
    {
        var existingColumns = await GetTableColumnsAsync(db, "ParticipantApplications");

        foreach (var (columnName, sql) in ApplicationColumnMigrations)
        {
            if (!existingColumns.Contains(columnName))
                await db.Database.ExecuteSqlRawAsync(sql);
        }
    }

    private static async Task MigrateParticipantVotesAsync(AppDbContext db)
    {
        var columns = await GetTableColumnsAsync(db, "ParticipantVotes");
        if (!columns.Contains("Priority"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE ParticipantVotes ADD COLUMN Priority INTEGER NOT NULL DEFAULT 1");
        if (!columns.Contains("IsExplicitNone"))
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE ParticipantVotes ADD COLUMN IsExplicitNone INTEGER NOT NULL DEFAULT 0");

        await db.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS IX_ParticipantVotes_Voter_Target_Type");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS IX_ParticipantVotes_Voter_Type_Priority
                ON ParticipantVotes (VoterApplicationId, VoteType, Priority);
            """);
    }

    private static async Task<HashSet<string>> GetTableColumnsAsync(AppDbContext db, string tableName)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var connection = db.Database.GetDbConnection();

        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName})";

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(1));

        return columns;
    }
}
