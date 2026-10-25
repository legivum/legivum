using Legivum.Architecture.Tests.Policy;

namespace Legivum.Architecture.Tests;

public sealed class ArchitecturePolicyTests
{
    [Theory]
    [InlineData("CatalogEntryId", "LibraryId", false)]
    [InlineData("CatalogEntryId", "OtherLibraryId", true)]
    [InlineData("EditionId", "LibraryId", true)]
    public void MediaBridge_AllowsOnlyTheReviewedBindingRelationship(string entryKey, string libraryKey, bool rejected)
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Media/Infrastructure/RelationalModelBridgeConfiguration.cs",
            $$"""
            using Microsoft.EntityFrameworkCore;
            namespace Legivum.Modules.Media.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(ModelBuilder modelBuilder)
                {
                    ArgumentNullException.ThrowIfNull(modelBuilder);
                    modelBuilder.Entity("Legivum.Modules.Media.Domain.BookCover")
                        .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", null)
                        .WithMany(null).HasForeignKey("{{entryKey}}", "{{libraryKey}}")
                        .HasPrincipalKey("Id", "LibraryId").OnDelete(DeleteBehavior.Restrict)
                        .HasConstraintName("fk_book_covers_library_editions_entry_library");
                }
            }
            """);
        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);
        Assert.Equal(rejected, violations.Any(violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge));
    }

    [Fact]
    public void Repository_WhenEvaluated_HasNoArchitectureViolations()
    {
        string repositoryRoot = RepositoryRoot.Find();

        IReadOnlyList<ArchitectureViolation> violations = ArchitecturePolicy.Evaluate(repositoryRoot);

        Assert.Empty(violations);
    }

    [Fact]
    public void BackendPolicy_WhenDomainUsesEntityFramework_ReportsDomainFrameworkDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Domain/Book.cs",
            """
            using Microsoft.EntityFrameworkCore;
            namespace Legivum.Modules.Catalog.Domain;
            internal sealed class Book : DbContext { }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.DomainFrameworkDependency);
    }

    [Fact]
    public void BackendPolicy_WhenModuleUsesAnotherModuleInternal_ReportsCrossModuleInternalDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Features/AddCopy/AddCopy.cs",
            """
            using Legivum.Modules.Catalog.Domain;
            namespace Legivum.Modules.Libraries.Features.AddCopy;
            internal sealed class AddCopy(Book book) { }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleInternalDependency);
    }

    [Fact]
    public void BackendPolicy_WhenModuleUsesAnotherModuleContract_AllowsDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Features/AddCopy/AddCopy.cs",
            """
            using Legivum.Modules.Catalog.Contracts;
            namespace Legivum.Modules.Libraries.Features.AddCopy;
            internal sealed class AddCopy(CatalogEditionId editionId) { }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(violations, violation => violation.RuleId == RuleIds.CrossModuleInternalDependency);
    }

    [Fact]
    public void BackendPolicy_WhenEndpointUsesInfrastructure_ReportsEndpointLayerDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Endpoints/CreateBookEndpoint.cs",
            """
            using Legivum.Modules.Catalog.Infrastructure;
            namespace Legivum.Modules.Catalog.Endpoints;
            internal sealed class CreateBookEndpoint(CatalogDbContext database) { }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.EndpointLayerDependency);
    }

    [Fact]
    public void BackendPolicy_WhenContractUsesDomain_ReportsContractModelLeak()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Contracts/BookResponse.cs",
            """
            using Legivum.Modules.Catalog.Domain;
            namespace Legivum.Modules.Catalog.Contracts;
            public sealed record BookResponse(Book Book);
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.ContractModelLeak);
    }

    [Theory]
    [InlineData("IGenericRepository")]
    [InlineData("GenericCrudService")]
    [InlineData("CrudService")]
    public void BackendPolicy_WhenGenericCrudTypeIsDeclared_ReportsGenericCrudAbstraction(string typeName)
    {
        SourceFile source = SourceFile.CSharp(
            $"src/BuildingBlocks/{typeName}.cs",
            $$"""
            namespace Legivum.BuildingBlocks;
            internal interface {{typeName}}<T> { }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.GenericCrudAbstraction);
    }

    [Fact]
    public void BackendPolicy_WhenEntityConfigurationLivesOutsideInfrastructure_ReportsEntityConfigurationOwnership()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Features/BookConfiguration.cs",
            """
            using Microsoft.EntityFrameworkCore;
            using Microsoft.EntityFrameworkCore.Metadata.Builders;
            namespace Legivum.Modules.Catalog.Features;
            internal sealed class BookConfiguration : IEntityTypeConfiguration<Book> { }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.EntityConfigurationOwnership);
    }

    [Fact]
    public void BackendPolicy_WhenForbiddenTextExistsOnlyInCommentsOrStrings_DoesNotReportViolation()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Domain/Book.cs",
            """
            namespace Legivum.Modules.Catalog.Domain;
            // using Microsoft.EntityFrameworkCore;
            internal sealed class Book
            {
                private const string Example = "Legivum.Modules.Libraries.Infrastructure";
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Empty(violations);
    }

    [Fact]
    public void BackendPolicy_WhenGlobalUsingCanHideLayerDependency_ReportsBoundaryBypass()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/GlobalUsings.cs",
            "global using Microsoft.EntityFrameworkCore;\n");

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.GlobalUsingBoundaryBypass);
    }

    [Fact]
    public void BackendPolicy_WhenModuleUsesUnknownLayerFolder_ReportsModuleLayout()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Persistence/CatalogDbContext.cs",
            "namespace Legivum.Modules.Catalog.Persistence;\ninternal sealed class CatalogDbContext { }\n");

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.ModuleLayout);
    }

    [Fact]
    public void BackendPolicy_WhenEntityHasMultipleConfigurations_ReportsEntityConfigurationOwnership()
    {
        SourceFile first = SourceFile.CSharp(
            "src/Modules/Catalog/Infrastructure/BookConfiguration.cs",
            "internal sealed class BookConfiguration : IEntityTypeConfiguration<Book> { }\n");
        SourceFile second = SourceFile.CSharp(
            "src/Modules/Catalog/Infrastructure/AlternateBookConfiguration.cs",
            "internal sealed class AlternateBookConfiguration : IEntityTypeConfiguration<Domain.Book> { }\n");

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([first, second]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.EntityConfigurationOwnership);
    }

    [Fact]
    public void BackendPolicy_WhenHostUsesModuleDomain_ReportsCompositionRootInternalDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Legivum.Host/HostApplication.cs",
            "using Legivum.Modules.Catalog.Domain;\ninternal sealed class HostApplication { }\n");

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CompositionRootInternalDependency);
    }

    [Fact]
    public void BackendPolicy_WhenManagementUsesModuleInfrastructure_ReportsCompositionRootInternalDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Legivum.Management/ManagementApplication.cs",
            "using Legivum.Modules.IdentityAccess.Infrastructure;\ninternal sealed class ManagementApplication { }\n");

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CompositionRootInternalDependency);
    }

    [Fact]
    public void BackendPolicy_WhenManagementUsesModuleContract_AllowsDependency()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Legivum.Management/ManagementApplication.cs",
            "using Legivum.Modules.IdentityAccess.Contracts;\ninternal sealed class ManagementApplication { }\n");

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(violations, violation => violation.RuleId == RuleIds.CompositionRootInternalDependency);
    }

    [Fact]
    public void BackendPolicy_WhenCrossModuleRelationalBridgeIsOutsideAllowlist_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/CopyConfiguration.cs",
            """
            using Microsoft.EntityFrameworkCore;
            using Microsoft.EntityFrameworkCore.Metadata.Builders;
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal sealed class CopyConfiguration : IEntityTypeConfiguration<Domain.Copy>
            {
                public void Configure(EntityTypeBuilder<Domain.Copy> builder)
                {
                    builder.HasOne().WithMany().HasPrincipalKey("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", "Id", "LibraryId");
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenCrossModuleRelationalBridgeIsInsideAllowlist_AllowsBridge()
    {
        string repositoryRoot = RepositoryRoot.Find();
        const string path = "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs";
        SourceFile source = SourceFile.CSharp(
            path,
            File.ReadAllText(Path.Combine(repositoryRoot, path)));

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.DoesNotContain(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenBridgeUsesAllowlistFilenameOutsideExactPath_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Catalog/Infrastructure/RelationalModelBridgeConfiguration.cs",
            """
            namespace Legivum.Modules.Catalog.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(dynamic builder)
                {
                    builder.HasOne("Legivum.Modules.Libraries.Domain.Copy");
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenExactBridgeTargetsAnotherModuleInternal_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs",
            """
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(dynamic builder)
                {
                    builder.HasOne("Legivum.Modules.IdentityAccess.Domain.WebSession");
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenExactBridgeUsesApprovedTypeInAnUnapprovedRelationship_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs",
            """
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(dynamic modelBuilder)
                {
                    modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Library")
                        .HasOne("Legivum.Modules.Catalog.Domain.Work")
                        .WithMany().HasForeignKey("Id")
                        .HasConstraintName("fk_smuggled");
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenExactBridgeUsesApprovedRelationshipWithWrongForeignKey_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs",
            """
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(dynamic modelBuilder)
                {
                    modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Copy")
                        .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding")
                        .WithMany(null).HasForeignKey("CreatedByAccountId")
                        .HasPrincipalKey("Id").OnDelete(null)
                        .HasConstraintName("fk_smuggled");
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenExactBridgeHidesApprovedTypeBehindAVariable_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs",
            """
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(dynamic modelBuilder)
                {
                    string target = "Legivum.Modules.Catalog.Domain.LibraryEditionBinding";
                    modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Copy")
                        .HasOne(target).WithMany(null)
                        .HasForeignKey("CatalogEntryId", "LibraryId")
                        .HasPrincipalKey("Id", "LibraryId")
                        .OnDelete(null)
                        .HasConstraintName("fk_copies_library_editions_catalog_entry_library");
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Fact]
    public void BackendPolicy_WhenBridgeOutsideAllowlistUsesALocalDeclaration_ReportsCrossModuleRelationalBridge()
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/CopyConfiguration.cs",
            """
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal sealed class CopyConfiguration
            {
                internal static void Configure(dynamic builder)
                {
                    var relationship = builder
                        .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding")
                        .WithMany(null);
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Theory]
    [InlineData("const string prefix = \"Legivum.Modules.Catalog.Domain.\"; builder.HasOne(prefix + \"LibraryEditionBinding\");")]
    [InlineData("string type = $\"Legivum.Modules.Catalog.Domain.{nameof(RelationalModelBridgeConfiguration)}\"; builder.HasOne(type);")]
    [InlineData("ConfigureHidden(builder);")]
    internal void BackendPolicy_WhenExactBridgeUsesIndirectSyntax_ReportsCrossModuleRelationalBridge(string statement)
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/RelationalModelBridgeConfiguration.cs",
            $$"""
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal static class RelationalModelBridgeConfiguration
            {
                internal static void Configure(dynamic builder)
                {
                    {{statement}}
                }
                private static void ConfigureHidden(dynamic builder) { }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }

    [Theory]
    [InlineData("builder.HasOne(\"Legivum.\" + \"Modules.Catalog.Domain.LibraryEditionBinding\");")]
    [InlineData("builder.HasOne($\"Legivum.Modules.Catalog.Domain.{target}\");")]
    [InlineData("builder.HasOne(target);")]
    internal void BackendPolicy_WhenOtherConfigurationIndirectionTargetsStringMetadata_ReportsCrossModuleRelationalBridge(
        string statement)
    {
        SourceFile source = SourceFile.CSharp(
            "src/Modules/Libraries/Infrastructure/CopyConfiguration.cs",
            $$"""
            namespace Legivum.Modules.Libraries.Infrastructure;
            internal sealed class CopyConfiguration
            {
                internal static void Configure(dynamic builder, string target)
                {
                    {{statement}}
                }
            }
            """);

        IReadOnlyList<ArchitectureViolation> violations = CSharpArchitecturePolicy.Evaluate([source]);

        Assert.Contains(violations, violation => violation.RuleId == RuleIds.CrossModuleRelationalBridge);
    }
}
