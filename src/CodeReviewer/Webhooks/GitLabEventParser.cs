using System.Text.Json;
using CodeReviewer.Persistence;

namespace CodeReviewer.Webhooks;

/// <summary>
/// Turns an authenticated payload into the minimal inbox entry. Only IDs, a commit SHA and a time leave this class. The
/// comment text is inspected here and never stored, and URLs from the payload are never read.
/// </summary>
internal sealed class GitLabEventParser(TimeProvider timeProvider)
{
    private const string NoteKind = "note";
    private const string MergeRequestKind = "merge_request";
    private const string PipelineKind = "pipeline";
    private const string OtherKind = "other";

    public WebhookEvent Parse(ProjectContext project, string deliveryKey, ReadOnlyMemory<byte> body)
    {
        string kind = OtherKind;
        try
        {
            using JsonDocument document = JsonDocument.Parse(
                body,
                new JsonDocumentOptions { MaxDepth = EventJson.MaxDepth });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new WebhookEvent(WebhookEventResult.Malformed, kind);
            }

            kind = ReadKind(root);
            if (kind == OtherKind)
            {
                return new WebhookEvent(WebhookEventResult.Ignored, kind);
            }

            if (!ProjectIdScanner.TryRead(body.Span, out long projectId) || projectId != project.Key.ProjectId)
            {
                return new WebhookEvent(WebhookEventResult.WrongProject, kind);
            }

            return kind switch
            {
                NoteKind => ReadNote(project, deliveryKey, root),
                MergeRequestKind => ReadMergeRequest(project, deliveryKey, root),
                _ => ReadPipeline(project, deliveryKey, root)
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return new WebhookEvent(WebhookEventResult.Malformed, kind);
        }
    }

    private static string ReadKind(JsonElement root) => root.GetText("object_kind") switch
    {
        NoteKind => NoteKind,
        MergeRequestKind => MergeRequestKind,
        PipelineKind => PipelineKind,
        _ => OtherKind
    };

    private WebhookEvent ReadNote(ProjectContext project, string deliveryKey, JsonElement root)
    {
        if (root.GetObject("object_attributes") is not JsonElement note)
        {
            return new WebhookEvent(WebhookEventResult.Malformed, NoteKind);
        }

        if (note.GetText("noteable_type") != "MergeRequest")
        {
            return new WebhookEvent(WebhookEventResult.Ignored, NoteKind);
        }

        if (root.GetObject("merge_request") is not JsonElement mergeRequest
            || mergeRequest.GetId("iid") is not long iid
            || note.GetId("id") is not long noteId
            || note.GetId("author_id") is not long authorId)
        {
            return new WebhookEvent(WebhookEventResult.Malformed, NoteKind);
        }

        if (mergeRequest.GetId("target_project_id") != project.Key.ProjectId)
        {
            return new WebhookEvent(WebhookEventResult.WrongProject, NoteKind);
        }

        bool isNew = note.GetText("action") == "create";
        BotIdentity? bot = project.Runtime.Bot;
        long actorId = root.GetObject("user")?.GetId("id") ?? authorId;
        if (bot is not null && (actorId == bot.UserId || (isNew && authorId == bot.UserId)))
        {
            // Reacting to the bot's own summary updates would refresh the summary again and again.
            return new WebhookEvent(WebhookEventResult.Ignored, NoteKind);
        }

        bool isCommand = isNew
            && IsPublicUserNote(root, note)
            && MayContainCommand(project, bot, note.GetText("note"));
        return Store(NoteKind, new NewInboxEntry(
            project.Key,
            deliveryKey,
            isCommand ? InboxKind.Command : InboxKind.Refresh,
            iid,
            isCommand ? noteId : null,
            isCommand ? authorId : null,
            PipelineId: null,
            CommitSha: null,
            note.GetTime(isNew ? "created_at" : "updated_at") ?? timeProvider.GetUtcNow()));
    }

    private WebhookEvent ReadMergeRequest(ProjectContext project, string deliveryKey, JsonElement root)
    {
        if (root.GetObject("object_attributes") is not JsonElement mergeRequest
            || mergeRequest.GetId("iid") is not long iid)
        {
            return new WebhookEvent(WebhookEventResult.Malformed, MergeRequestKind);
        }

        if (mergeRequest.GetId("target_project_id") != project.Key.ProjectId)
        {
            return new WebhookEvent(WebhookEventResult.WrongProject, MergeRequestKind);
        }

        return Store(MergeRequestKind, new NewInboxEntry(
            project.Key,
            deliveryKey,
            InboxKind.Refresh,
            iid,
            NoteId: null,
            AuthorId: null,
            PipelineId: null,
            CommitSha: null,
            mergeRequest.GetTime("updated_at") ?? timeProvider.GetUtcNow()));
    }

    private WebhookEvent ReadPipeline(ProjectContext project, string deliveryKey, JsonElement root)
    {
        if (root.GetObject("object_attributes") is not JsonElement pipeline
            || pipeline.GetId("id") is not long pipelineId)
        {
            return new WebhookEvent(WebhookEventResult.Malformed, PipelineKind);
        }

        // A fork's pipeline can name a merge request of its upstream project. That IID means nothing here.
        long? iid = root.GetObject("merge_request") is JsonElement mergeRequest
            && mergeRequest.GetId("target_project_id") == project.Key.ProjectId
                ? mergeRequest.GetId("iid")
                : null;
        return Store(PipelineKind, new NewInboxEntry(
            project.Key,
            deliveryKey,
            InboxKind.Refresh,
            iid,
            NoteId: null,
            AuthorId: null,
            pipelineId,
            ReadCommitSha(pipeline),
            pipeline.GetTime("finished_at") ?? timeProvider.GetUtcNow()));
    }

    private static bool IsPublicUserNote(JsonElement root, JsonElement note) =>
        note.IsFalse("system")
            && note.IsFalseOrMissing("internal")
            && note.IsFalseOrMissing("confidential")
            && root.GetText("event_type") != "confidential_note";

    /// <summary>
    /// Returns false only when the comment certainly holds no command. The command processor reads the current comment
    /// from GitLab and decides, so an unknown bot name or unreadable text counts as a possible command.
    /// </summary>
    private static bool MayContainCommand(ProjectContext project, BotIdentity? bot, string? text)
    {
        if (bot is null || text is null)
        {
            return true;
        }

        string? alias = project.Settings.TextAlias;
        return text.Contains(bot.Username, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(alias) && text.Contains(alias.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadCommitSha(JsonElement pipeline) =>
        pipeline.GetText("sha") is { Length: 40 or 64 } sha && sha.All(char.IsAsciiHexDigit) ? sha : null;

    private static WebhookEvent Store(string kind, NewInboxEntry entry) =>
        new(WebhookEventResult.Store, kind, entry);
}
