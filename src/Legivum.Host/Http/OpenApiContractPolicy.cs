using System.Reflection;
using System.Text.Json.Nodes;
using Legivum.BuildingBlocks.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Legivum.Host.Http;

internal static class OpenApiContractPolicy
{
    private const string CookieAuthenticationScheme = "cookieAuth";
    private const string AccessKeyScheme = "accessKey";

    internal static Task CustomizeDocument(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken __)
    {
        document.Info.Title = ApiContract.Name;
        document.Info.Version = ApiContract.Version;
        document.Info.Description = "The versioned HTTP API for Legivum.";
        document.Servers =
        [
            new OpenApiServer
            {
                Url = "/",
            },
        ];
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??=
            new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[CookieAuthenticationScheme] =
            new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Cookie,
                Name = "legivum_session",
                Description = "Opaque same-origin browser session cookie.",
            };
        document.Components.SecuritySchemes["nativeBearerAuth"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Native access token with the legivum.api scope and an active device session.",
        };

        document.Components.SecuritySchemes[AccessKeyScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Access key of an account, for its own programs and devices. " +
                "Works only on the operations that name it, with the permissions they list.",
        };

        foreach (OpenApiOperation operation in document.Paths.Values
            .SelectMany(path =>
                (path.Operations ?? new Dictionary<HttpMethod, OpenApiOperation>()).Values))
        {
            if (operation.OperationId is
                "getCurrentAccount" or
                "logoutCurrentSession" or
                "listAccessKeys" or
                "createAccessKey" or
                "revokeAccessKey" or
                "listAssistantConnections" or
                "disconnectAssistant" or
                "reviewAssistantRequest" or
                "answerAssistantRequest" or
                "createLibrary" or
                "listLibraries" or
                "createLibraryInvitation" or
                "listLibraryInvitations" or
                "revokeLibraryInvitation" or
                "listLibraryMembers" or
                "changeLibraryMemberRole" or
                "removeLibraryMember" or
                "acceptLibraryInvitation" or
                "addLibraryBook" or
                "listLibraryBooks" or
                "listLibraryPublishers" or
                "listLibraryAuthors" or
                "renameLibraryPublishers" or
                "renameLibraryAuthors" or
                "listLibraryCategories" or
                "getBookCategories" or
                "createLibraryCategory" or
                "changeLibraryCategory" or
                "removeLibraryCategory" or
                "changeBookCategories" or
                "setBookCategories" or
                "previewBookImport" or
                "addImportedBooks" or
                "listBookImports" or
                "previewBookImportUndo" or
                "undoBookImport" or
                "previewLibraryTakeBack" or
                "takeBackLibrary" or
                "getLibraryBookMetadata" or
                "updateLibraryBookMetadata" or
                "getLibraryBookCover" or
                "getLibraryBookCoverContent" or
                "getLibraryBookSpineContent" or
                "uploadLibraryBookSpine" or
                "removeLibraryBookSpine" or
                "uploadLibraryBookCover" or
                "removeLibraryBookCover" or
                "createLibraryLocation" or
                "listLibraryLocations" or
                "getLibraryCopy" or
                "updateLibraryCopy" or
                "archiveLibraryCopy" or
                "restoreLibraryCopy" or
                "startReading" or
                "listReadings" or
                "getReading" or
                "getReadingStates" or
                "setWorkRating" or
                "removeWorkRating" or
                "exportLibraryBooks" or
                "exportReadings" or
                "listBookNotes" or
                "listReadingNotes" or
                "setReadingNote" or
                "setReadingTimes" or
                "removeReadingNote" or
                "changeReadingStatus" or
                "appendReadingProgress" or
                "correctReadingHistory" or
                "reopenReadingAttempt" or
                "trashReadingAttempt" or
                "restoreReadingAttempt" or
                "startReadingSession" or
                "listReadingSessions" or
                "stopReadingSession" or
                "recordReadingSession" or
                "correctReadingSession" or
                "trashReadingSession" or
                "restoreReadingSession" or
                "getToReadList" or
                "getToReadWorks" or
                "addToReadEntry" or
                "changeToReadNote" or
                "moveToReadEntry" or
                "connectToReadEntry" or
                "declineToReadMatch" or
                "removeToReadEntry" or
                "restoreToReadEntry" or
                "getYearlyReadingGoal" or
                "setYearlyReadingGoal" or
                "removeYearlyReadingGoal" or
                "applySyncReadingProgress" or
                "pullSyncLibraries")
            {
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(
                            CookieAuthenticationScheme,
                            document,
                            externalResource: null)] = [],
                    },
                ];
            }

            if (operation.OperationId is "pullSyncLibraries")
            {
                operation.Security!.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("nativeBearerAuth", document, externalResource: null)] = [],
                });
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Page size between 1 and 500. Defaults to 100.";
                OpenApiSchema limitSchema = GetMutableSchema(limit);
                limitSchema.Type = JsonSchemaType.Integer;
                limitSchema.Format = "int32";
                limitSchema.Minimum = "1";
                limitSchema.Maximum = "500";
                limitSchema.Default = JsonValue.Create(100);
                OpenApiParameter cursor = GetParameter(operation, "cursor");
                cursor.Description = "Opaque account-bound continuation. Omit for a new baseline; 410 requires a full resync.";
                GetMutableSchema(cursor).MinLength = 1;
                GetMutableSchema(cursor).MaxLength = 2048;
            }

            if (operation.OperationId is
                "logoutCurrentSession" or
                "createLibrary" or
                "createLibraryInvitation" or
                "revokeLibraryInvitation" or
                "changeLibraryMemberRole" or
                "removeLibraryMember" or
                "acceptLibraryInvitation" or
                "addLibraryBook" or
                "renameLibraryPublishers" or
                "renameLibraryAuthors" or
                "createLibraryCategory" or
                "changeLibraryCategory" or
                "removeLibraryCategory" or
                "changeBookCategories" or
                "setBookCategories" or
                "previewBookImport" or
                "addImportedBooks" or
                "undoBookImport" or
                "previewLibraryTakeBack" or
                "takeBackLibrary" or
                "updateLibraryBookMetadata" or
                "uploadLibraryBookSpine" or
                "removeLibraryBookSpine" or
                "uploadLibraryBookCover" or
                "removeLibraryBookCover" or
                "createLibraryLocation" or
                "updateLibraryCopy" or
                "archiveLibraryCopy" or
                "restoreLibraryCopy" or
                "startReading" or
                "setWorkRating" or
                "removeWorkRating" or
                "setReadingNote" or
                "setReadingTimes" or
                "removeReadingNote" or
                "changeReadingStatus" or
                "appendReadingProgress" or
                "correctReadingHistory" or
                "reopenReadingAttempt" or
                "trashReadingAttempt" or
                "restoreReadingAttempt" or
                "startReadingSession" or
                "stopReadingSession" or
                "recordReadingSession" or
                "correctReadingSession" or
                "trashReadingSession" or
                "restoreReadingSession" or
                "addToReadEntry" or
                "changeToReadNote" or
                "moveToReadEntry" or
                "connectToReadEntry" or
                "declineToReadMatch" or
                "removeToReadEntry" or
                "restoreToReadEntry" or
                "setYearlyReadingGoal" or
                "removeYearlyReadingGoal" or
                "applySyncReadingProgress")
            {
                AddRequiredHeader(
                    operation,
                    "X-CSRF-Token",
                    "Antiforgery request token issued for the current session.");
            }

            if (operation.OperationId is
                "createLibrary" or
                "createLibraryInvitation" or
                "addLibraryBook" or
                "addToReadEntry" or
                "createLibraryLocation" or
                "uploadLibraryBookSpine" or
                "removeLibraryBookSpine" or
                "uploadLibraryBookCover" or
                "removeLibraryBookCover")
            {
                OpenApiParameter idempotencyKey = operation.Parameters?
                    .OfType<OpenApiParameter>()
                    .Single(parameter => string.Equals(
                        parameter.Name,
                        "Idempotency-Key",
                        StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        "The idempotency header is missing from OpenAPI.");
                idempotencyKey.Required = true;
                idempotencyKey.Description =
                    "Actor-scoped UUID used to safely replay this create request.";
                idempotencyKey.Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Format = "uuid",
                };
            }

            if (operation.OperationId is
                "listLibraries" or
                "listLibraryBooks" or
                "listReadings" or
                "listReadingSessions")
            {
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Page size between 1 and 50. Defaults to 20.";
                OpenApiSchema limitSchema = GetMutableSchema(limit);
                limitSchema.Minimum = "1";
                limitSchema.Maximum = "50";

                OpenApiParameter cursor = GetParameter(operation, "cursor");
                cursor.Description = "Opaque cursor returned by the previous page.";
                OpenApiSchema cursorSchema = GetMutableSchema(cursor);
                cursorSchema.MinLength = 44;
                cursorSchema.MaxLength = 44;
            }

            if (operation.OperationId is "listLibraryInvitations" or "listLibraryMembers")
            {
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Page size between 1 and 50. Defaults to 25.";
                OpenApiSchema limitSchema = GetMutableSchema(limit);
                limitSchema.Minimum = "1";
                limitSchema.Maximum = "50";

                OpenApiParameter cursor = GetParameter(operation, "cursor");
                cursor.Description = "Opaque cursor returned by the previous page.";
                GetMutableSchema(cursor).MaxLength = 512;
            }

            if (operation.OperationId is "searchIntakeBooks")
            {
                OpenApiParameter text = GetParameter(operation, "text");
                text.Description = "Words read off the cover or typed: title, author, publisher.";
                text.Required = true;
                OpenApiSchema textSchema = GetMutableSchema(text);
                textSchema.MinLength = 1;
                textSchema.MaxLength = 400;
                textSchema.Default = null;
            }

            if (operation.OperationId is "listLibraryBooks")
            {
                OpenApiParameter state = GetParameter(operation, "state");
                state.Description =
                    "Copy lifecycle state. Defaults to Active.";
                SetStringEnum(GetMutableSchema(state), "Active", "Archived");
                OpenApiParameter sort = GetParameter(operation, "sort");
                sort.Description =
                    "Newest first by default; Year is newest first too, Author goes by surname. Books without the value come last.";
                SetStringEnum(GetMutableSchema(sort), "Newest", "Title", "Author", "Publisher", "Year", "Series");
                GetParameter(operation, "category").Description =
                    "Only books in this category of the library or in one below it.";
                GetParameter(operation, "withoutCategory").Description =
                    "Only books in no category of the library. Cannot be used together with category.";
            }

            if (operation.OperationId is "exportLibraryBooks" or "exportReadings")
            {
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Rows of one page between 1 and 50. Defaults to 50.";
                GetMutableSchema(limit).Minimum = "1";
                GetMutableSchema(limit).Maximum = "50";
            }

            if (operation.OperationId is "listReadingNotes")
            {
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Maximum notes between 1 and 50. Defaults to 20.";
                GetMutableSchema(limit).Minimum = "1";
                GetMutableSchema(limit).Maximum = "50";
                OpenApiParameter query = GetParameter(operation, "query");
                query.Description = "Words to look for. Case and accents do not matter.";
                GetMutableSchema(query).MaxLength = 100;
            }

            if (operation.OperationId is "listReadingSessions")
            {
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Maximum recent sessions between 1 and 50. Defaults to 20.";
                OpenApiSchema limitSchema = GetMutableSchema(limit);
                limitSchema.Minimum = "1";
                limitSchema.Maximum = "50";
            }

            if (operation.OperationId is "listProgramBooks" or "listProgramToRead")
            {
                OpenApiSchema limitSchema = GetMutableSchema(GetParameter(operation, "limit"));
                limitSchema.Minimum = "1";
                limitSchema.Maximum = operation.OperationId is "listProgramBooks" ? "50" : "100";
            }
        }

        DescribeAccessKeys(document, context);
        return Task.CompletedTask;
    }

    // Read from the endpoints themselves, so the document cannot promise more or
    // less than the server allows.
    private static void DescribeAccessKeys(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context)
    {
        Dictionary<string, AccessKeyOpening> openings = context.DescriptionGroups
            .SelectMany(group => group.Items)
            .Select(item => item.ActionDescriptor.EndpointMetadata)
            .Where(metadata => metadata.OfType<AccessKeyOpening>().Any())
            .ToDictionary(
                metadata => metadata.OfType<IEndpointNameMetadata>().Last().EndpointName,
                metadata => metadata.OfType<AccessKeyOpening>().Last(),
                StringComparer.Ordinal);
        foreach (OpenApiOperation operation in document.Paths.Values
            .SelectMany(path => path.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>()))
        {
            if (operation.OperationId is null ||
                !openings.TryGetValue(operation.OperationId, out AccessKeyOpening? opening))
            {
                continue;
            }
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(AccessKeyScheme, document, externalResource: null)] = [],
            });
            operation.Description = string.Concat(
                operation.Description,
                " Access key permissions: ",
                string.Join(", ", opening.Permissions),
                ".");
        }
    }

    internal static Task CustomizeSchema(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken _)
    {
        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            { DeclaringType: { } syncType, Name: { } syncProperty })
        {
            if (syncType.FullName == "Legivum.Modules.Sync.Contracts.LibraryPullResponse")
            {
                if (syncProperty == "Phase") SetStringEnum(schema, "Baseline", "Changes");
                if (syncProperty == "Items") schema.MaxItems = 500;
                if (syncProperty == "NextCursor") { schema.MinLength = 1; schema.MaxLength = 2048; }
            }
            if (syncType.FullName == "Legivum.Modules.Sync.Contracts.LibraryPullItemResponse")
            {
                if (syncProperty == "State") SetStringEnum(schema, "Upserted", "Removed");
                if (syncProperty == "Version")
                {
                    schema.Pattern = "^(0|[1-9][0-9]{0,18})$";
                    schema.MinLength = 1;
                    schema.MaxLength = 19;
                }
            }
        }
        if (IsProblemDetailsStatus(context.JsonPropertyInfo?.AttributeProvider))
        {
            schema.Type = JsonSchemaType.Integer | JsonSchemaType.Null;
            schema.Format = "int32";
            schema.Pattern = null;
        }

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } declaringType,
                Name: { } propertyName,
            } && string.Equals(
                declaringType.FullName,
                "Legivum.Modules.Libraries.Contracts.CreateLibraryRequest",
                StringComparison.Ordinal))
        {
            if (propertyName == "Name")
            {
                schema.MinLength = 1;
                schema.MaxLength = 120;
            }
            else if (propertyName == "Description")
            {
                schema.MaxLength = 2_000;
            }
        }

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } bookRequestType,
                Name: { } bookPropertyName,
            } && bookRequestType.FullName is
                "Legivum.Modules.Libraries.Contracts.AddBookRequest" or
                "Legivum.Modules.Libraries.Contracts.UpdateBookMetadataRequest")
        {
            ConfigureBookRequestProperty(schema, bookPropertyName);
        }

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } copyRequestType,
                Name: { } copyPropertyName,
            } && copyRequestType.FullName is
                "Legivum.Modules.Libraries.Contracts.AddBookRequest" or
                "Legivum.Modules.Libraries.Contracts.ReuseSharedBookRequest" or
                "Legivum.Modules.Libraries.Contracts.UpdateCopyRequest")
        {
            ConfigureCopyRequestProperty(schema, copyPropertyName);
        }

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } responseType,
                Name: { } responsePropertyName,
            })
        {
            ConfigureBookResponseProperty(
                schema,
                responseType.FullName,
                responsePropertyName);
        }

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } readingType,
                Name: { } readingProperty,
            })
        {
            ConfigureReadingProperty(schema, readingType.FullName, readingProperty);
            ConfigurePlanningProperty(schema, readingType.FullName, readingProperty);
            ConfigureImportProperty(schema, readingType.FullName, readingProperty);
        }

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } invitationType,
                Name: { } invitationProperty,
            })
        {
            ConfigureInvitationProperty(
                schema,
                invitationType.FullName,
                invitationProperty);
            ConfigureLibraryProperty(
                schema,
                invitationType.FullName,
                invitationProperty);
            ConfigureAccessKeyProperty(
                schema,
                invitationType.FullName,
                invitationProperty);
        }

        return Task.CompletedTask;
    }

    private static void ConfigureAccessKeyProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        switch (declaringType, propertyName)
        {
            case ("Legivum.Modules.IdentityAccess.Contracts.AccessKeyResponse", "Status"):
            case ("Legivum.Modules.IdentityAccess.Contracts.AssistantConnectionResponse", "Status"):
                SetStringEnum(schema, "Active", "Expired", "Revoked");
                break;
            case ("Legivum.Modules.IdentityAccess.Contracts.CreateAccessKeyRequest", "ExpiresInDays"):
                schema.Type = JsonSchemaType.Integer;
                schema.Pattern = null;
                schema.Enum =
                [
                    JsonValue.Create(7),
                    JsonValue.Create(30),
                    JsonValue.Create(90),
                    JsonValue.Create(365),
                ];
                break;
            case ("Legivum.Modules.IdentityAccess.Contracts.CreateAccessKeyRequest", "Permissions"):
                schema.MinItems = 1;
                schema.MaxItems = 6;
                break;
        }
    }

    // Values the API already returns as fixed strings, published as enums so
    // clients get exact types instead of open strings.
    private static void ConfigureLibraryProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        // LibraryListItemResponse.Role stays an open string: the same shape is
        // synced into the offline store, which keeps roles from other server
        // versions rather than rejecting the library.
        switch (declaringType, propertyName)
        {
            case ("Legivum.Modules.Libraries.Contracts.LibraryMemberListItemResponse", "Role"):
                SetStringEnum(schema, "Owner", "Admin", "Editor", "Viewer");
                break;
            case ("Legivum.Modules.Libraries.Contracts.ChangeLibraryMemberRoleRequest", "Role"):
                SetStringEnum(schema, "Admin", "Editor", "Viewer");
                break;
            case ("Legivum.Modules.Libraries.Contracts.BookSearchItemResponse", "Format"):
                SetStringEnum(schema, "Print", "EBook", "Audiobook");
                break;
            case ("Legivum.Modules.Libraries.Contracts.BookSearchItemResponse", "Medium"):
                SetStringEnum(schema, "Physical", "Digital");
                break;
            case ("Legivum.Modules.Libraries.Contracts.BookSearchItemResponse", "CopyState"):
                SetStringEnum(schema, "Active", "Archived");
                break;
            case ("Legivum.Modules.Libraries.Contracts.BookSearchItemResponse", "ReadingStatus"):
                // The latest attempt's status; null before any reading.
                SetNullableStringEnum(schema, "Reading", "Paused", "Completed", "Abandoned");
                break;
        }
    }

    private static void ConfigureInvitationProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        if (declaringType ==
            "Legivum.Modules.Libraries.Contracts.CreateLibraryInvitationRequest" &&
            propertyName == "Role")
        {
            schema.MinLength = 5;
            schema.MaxLength = 16;
            SetStringEnum(schema, "Admin", "Editor", "Viewer");
        }
        else if (declaringType ==
            "Legivum.Modules.Libraries.Contracts.RevokeLibraryInvitationRequest" &&
            propertyName == "ExpectedRevision")
        {
            schema.Minimum = "1";
        }
        else if (declaringType is
            "Legivum.Modules.Libraries.Contracts.CreateLibraryInvitationResponse" or
            "Legivum.Modules.Libraries.Contracts.LibraryInvitationListItemResponse" or
            "Legivum.Modules.Libraries.Contracts.AcceptLibraryInvitationResponse" or
            "Legivum.Modules.Libraries.Contracts.InspectLibraryInvitationResponse" or
            "Legivum.Modules.Libraries.Contracts.AcceptNewLibraryInvitationResponse" &&
            propertyName == "Role")
        {
            SetStringEnum(schema, "Admin", "Editor", "Viewer");
        }
    }

    private static bool IsProblemDetailsStatus(
        ICustomAttributeProvider? attributeProvider) =>
        attributeProvider is PropertyInfo
        {
            Name: nameof(ProblemDetails.Status),
            DeclaringType: { } declaringType,
        }
        && typeof(ProblemDetails).IsAssignableFrom(declaringType);

    private static void ConfigureBookRequestProperty(
        OpenApiSchema schema,
        string propertyName)
    {
        switch (propertyName)
        {
            case "Title":
                schema.MinLength = 1;
                schema.MaxLength = 500;
                break;
            case "TitleLanguage":
            case "OriginalTitleLanguage":
            case "EditionLanguage":
                schema.MaxLength = 35;
                break;
            case "OriginalTitle":
            case "Subtitle":
                schema.MaxLength = 500;
                break;
            case "Publisher":
                schema.MaxLength = 300;
                break;
            case "PublicationPlace":
                schema.MaxLength = 200;
                break;
            case "EditionStatement":
                schema.MaxLength = 120;
                break;
            case "SeriesTitle":
                schema.MaxLength = 300;
                break;
            case "SeriesNumber":
                schema.MaxLength = 40;
                break;
            case "HeightMillimetres":
                schema.Minimum = "20";
                schema.Maximum = "2000";
                break;
            case "PublicationYear":
                schema.Minimum = "1";
                schema.Maximum = "9999";
                break;
            case "EditionNumber":
                schema.Minimum = "1";
                schema.Maximum = "1000000";
                break;
            case "PageCount":
            case "DurationSeconds":
                schema.Minimum = "1";
                schema.Maximum = "10000000";
                break;
            case "Authors":
            case "Translators":
                schema.MaxItems = 16;
                schema.Items = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MinLength = 1,
                    MaxLength = 300,
                };
                break;
            case "Format":
                SetStringEnum(schema, "Print", "EBook", "Audiobook");
                break;
            case "CopyMedium":
                SetStringEnum(schema, "Physical", "Digital");
                break;
        }
    }

    private static void ConfigureCopyRequestProperty(
        OpenApiSchema schema,
        string propertyName)
    {
        switch (propertyName)
        {
            case "Condition":
                schema.MaxLength = 120;
                break;
            case "AcquisitionSource":
                schema.MaxLength = 200;
                break;
            case "Note":
                schema.MaxLength = 2_000;
                break;
            case "Binding":
                schema.Description =
                    "Paperback, Hardcover, HardcoverWithJacket, Leather or Spiral; only for printed books.";
                break;
        }
    }

    private static void ConfigureBookResponseProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        bool isBookResponse = declaringType is
            "Legivum.Modules.Libraries.Contracts.BookCopyResponse" or
            "Legivum.Modules.Libraries.Contracts.BookListItemResponse" or
            "Legivum.Modules.Libraries.Contracts.BookMetadataResponse" or
            "Legivum.Modules.Libraries.Contracts.CopyDetailResponse";
        if (!isBookResponse)
        {
            return;
        }

        if (propertyName == "Format")
        {
            SetStringEnum(schema, "Print", "EBook", "Audiobook");
        }
        else if (propertyName == "Medium")
        {
            SetStringEnum(schema, "Physical", "Digital");
        }
        else if (propertyName == "State")
        {
            if (declaringType ==
                "Legivum.Modules.Libraries.Contracts.BookCopyResponse")
            {
                SetStringEnum(schema, "Active");
            }
            else
            {
                SetStringEnum(schema, "Active", "Archived");
            }
        }
    }

    private static void ConfigureReadingProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        if (declaringType ==
            "Legivum.Modules.Reading.Contracts.StartReadingRequest")
        {
            if (propertyName == "TargetKind")
            {
                SetStringEnum(schema, "LibraryCatalogEntry", "SharedEdition");
            }
            else if (propertyName == "Status")
            {
                SetStringEnum(schema, "Reading", "Completed");
            }
        }
        else if (declaringType ==
                 "Legivum.Modules.Reading.Contracts.ChangeReadingStatusRequest" &&
                 propertyName == "Status")
        {
            SetStringEnum(schema, "Reading", "Paused", "Completed", "Abandoned");
        }
        else if (declaringType ==
                 "Legivum.Modules.Reading.Contracts.AppendReadingProgressRequest" &&
                 propertyName == "Unit")
        {
            SetStringEnum(schema, "Page", "Percent", "Location", "Seconds");
        }
        else if (declaringType ==
                 "Legivum.Modules.Sync.Contracts.ApplyReadingProgressOperationRequest" &&
                 propertyName == "Unit")
        {
            schema.MinLength = 1;
            schema.MaxLength = 16;
            SetStringEnum(schema, "Page", "Percent", "Location", "Seconds");
        }
        else if (declaringType is
                     ("Legivum.Modules.Reading.Contracts.SetWorkRatingRequest" or
                      "Legivum.Modules.Reading.Contracts.WorkRatingResponse") &&
                 propertyName == "Stars")
        {
            schema.Minimum = "0.25";
            schema.Maximum = "5";
            schema.MultipleOf = 0.25m;
        }
        else if (declaringType is
                     "Legivum.Modules.Reading.Contracts.SetReadingNoteRequest")
        {
            if (propertyName == "Quote")
            {
                schema.MaxLength = 5_000;
            }
            else if (propertyName == "Text")
            {
                schema.MaxLength = 10_000;
            }
            else if (propertyName == "Page")
            {
                schema.Minimum = "1";
                schema.Maximum = "100000";
            }
        }
        else if (declaringType is
                     "Legivum.Modules.Reading.Contracts.ReadingAttemptResponse" &&
                 propertyName == "Status")
        {
            SetStringEnum(schema, "Reading", "Paused", "Completed", "Abandoned");
        }
        else if (declaringType is
                     "Legivum.Modules.Reading.Contracts.ReadingProgressResponse" &&
                 propertyName == "Unit")
        {
            SetStringEnum(schema, "Page", "Percent", "Location", "Seconds");
        }
        else if (declaringType is
                 "Legivum.Modules.Reading.Contracts.StartReadingSessionRequest" or
                 "Legivum.Modules.Reading.Contracts.RecordReadingSessionRequest" or
                 "Legivum.Modules.Reading.Contracts.CorrectReadingSessionRequest")
        {
            if (propertyName == "TimeZoneId")
            {
                schema.MinLength = 1;
                schema.MaxLength = 100;
            }
            else if (propertyName == "UtcOffsetMinutes")
            {
                schema.Minimum = "-840";
                schema.Maximum = "840";
            }
            else if (propertyName == "Note")
            {
                schema.MaxLength = 2_000;
            }
        }
        else if (declaringType ==
                     "Legivum.Modules.Reading.Contracts.StopReadingSessionRequest" &&
                 propertyName == "Note")
        {
            schema.MaxLength = 2_000;
        }
        else if (declaringType ==
                     "Legivum.Modules.Reading.Contracts.ReadingSessionResponse" &&
                 propertyName == "Source")
        {
            SetStringEnum(schema, "Web", "Manual");
        }
    }

    private static void ConfigurePlanningProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        switch (declaringType, propertyName)
        {
            case ("Legivum.Modules.Planning.Contracts.AddToReadEntryRequest", "TargetKind"):
                SetNullableStringEnum(schema, "LibraryCatalogEntry", "SharedEdition");
                break;
            case ("Legivum.Modules.Planning.Contracts.ConnectToReadEntryRequest", "TargetKind"):
                SetStringEnum(schema, "LibraryCatalogEntry", "SharedEdition");
                break;
            case ("Legivum.Modules.Planning.Contracts.AddToReadEntryRequest", "Title"):
            case ("Legivum.Modules.Planning.Contracts.AddToReadEntryRequest", "Note"):
            case ("Legivum.Modules.Planning.Contracts.ChangeToReadNoteRequest", "Note"):
                schema.MaxLength = 500;
                break;
            case ("Legivum.Modules.Planning.Contracts.AddToReadEntryRequest", "Author"):
                schema.MaxLength = 300;
                break;
            case ("Legivum.Modules.Planning.Contracts.ToReadReadingResponse", "Status"):
                SetStringEnum(schema, "Reading", "Paused");
                break;
            case ("Legivum.Modules.Planning.Contracts.SetYearlyGoalRequest", "TargetBooks"):
                schema.Minimum = "1";
                schema.Maximum = "1000";
                break;
        }
    }

    private static void ConfigureImportProperty(
        OpenApiSchema schema,
        string? declaringType,
        string propertyName)
    {
        switch (declaringType, propertyName)
        {
            case ("Legivum.Modules.Intake.Contracts.ImportBooksRequest", "Source"):
                schema.Pattern = "^[a-z-]{1,40}$";
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportBooksRequest", "Rows"):
                schema.MinItems = 1;
                schema.MaxItems = 200;
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportBookRow", "SourceId"):
                schema.MinLength = 1;
                schema.MaxLength = 100;
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportBookRow", "Place"):
                SetStringEnum(schema, "Shelf", "Archive", "None");
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportBookRow", "Status"):
                SetNullableStringEnum(schema, "ToRead", "Reading", "Finished", "Abandoned");
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportBookRow", "Notes"):
            case ("Legivum.Modules.Intake.Contracts.ImportBookRow", "Categories"):
                schema.MaxItems = 10;
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportRowResponse", "Status"):
                SetStringEnum(schema, "New", "Existing", "Doubtful", "Invalid", "Failed");
                break;
            case ("Legivum.Modules.Intake.Contracts.ImportRowResponse", "Problem"):
                SetNullableStringEnum(schema, "TooManyCategories");
                break;
            case ("Legivum.Modules.Intake.Contracts.KeptImportedBookResponse", "Reason"):
                SetStringEnum(schema, "Details", "Copy", "Cover", "Categories", "Reading", "ToRead", "InUse");
                break;
            case ("Legivum.Modules.Intake.Contracts.BookImportUndoPreviewResponse", "Kept"):
                schema.MaxItems = 100;
                break;
            case ("Legivum.Modules.Intake.Contracts.KeptCopiedBookResponse", "Reason"):
                SetStringEnum(schema, "New", "Details", "Copy", "Cover", "Categories", "Reading", "ToRead", "InUse");
                break;
            case ("Legivum.Modules.Intake.Contracts.LibraryTakeBackResponse", "LibraryStaysBecause"):
                SetNullableStringEnum(schema, "Books", "Places", "Categories", "Members", "Invitations");
                break;
            case ("Legivum.Modules.Intake.Contracts.LibraryTakeBackResponse", "Kept"):
                schema.MaxItems = 100;
                break;
            case ("Legivum.Modules.Intake.Contracts.CopiedLibraryRecords", "Books"):
            case ("Legivum.Modules.Intake.Contracts.CopiedLibraryRecords", "LocationIds"):
                schema.MaxItems = 10_000;
                break;
            case ("Legivum.Modules.Intake.Contracts.TakeBackLibraryRequest", "ConfirmationToken"):
            case ("Legivum.Modules.Intake.Contracts.UndoBookImportRequest", "ConfirmationToken"):
                schema.Pattern = "^[0-9a-f]{64}$";
                break;
        }
    }

    private static void SetStringEnum(
        OpenApiSchema schema,
        params string[] values) =>
        schema.Enum = [.. values.Select(value => JsonValue.Create(value))];

    private static void SetNullableStringEnum(
        OpenApiSchema schema,
        params string[] values) =>
        schema.Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value)), null!];

    private static void AddRequiredHeader(
        OpenApiOperation operation,
        string name,
        string description)
    {
        operation.Parameters ??= [];
        if (operation.Parameters.Any(parameter => string.Equals(
            parameter.Name,
            name,
            StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Header,
            Required = true,
            Description = description,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                MinLength = 1,
            },
        });
    }

    private static OpenApiParameter GetParameter(
        OpenApiOperation operation,
        string name) =>
        operation.Parameters?
            .OfType<OpenApiParameter>()
            .Single(parameter => string.Equals(
                parameter.Name,
                name,
                StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(
            $"The {name} parameter is missing from OpenAPI.");

    private static OpenApiSchema GetMutableSchema(OpenApiParameter parameter) =>
        parameter.Schema as OpenApiSchema
        ?? throw new InvalidOperationException(
            $"The {parameter.Name} parameter schema cannot be customized.");
}
