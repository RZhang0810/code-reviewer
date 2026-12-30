using System.Text.RegularExpressions;

namespace CodeReviewer.Commands;

/// <summary>
/// Reads review phrases such as <c>in-depth focus src/Api</c>, <c>incremental in-depth</c> or
/// <c>in-depth review of the login flow</c>. Depth and scope can come in any order. One unknown word outside a named
/// area makes the phrase ambiguous, and then a model decides.
/// </summary>
/// <remarks>
/// <c>fresh</c> combines with every review. <c>fresh incremental</c> and <c>fresh recheck</c> start new sessions but
/// keep the baseline and the findings, because a reset never deletes review history.
/// </remarks>
internal sealed partial class ReviewPhraseParser
{
    public const int MaxFocusLength = 500;

    public const string FocusMissing = "Which paths, component or behavior should I focus on?";

    private const string FocusTooLong = "The focus area is too long. Please describe it in one or two short sentences.";
    private const string FreshMisplaced = "To start new sessions, write fresh directly after the mention.";
    private const string OneDepth = "Please choose one depth: general or in-depth.";
    private const string OneScope = "Please choose one scope: full, focus, incremental or recheck.";

    private static readonly HashSet<string> Fillers =
    [
        "a", "again", "an", "and", "another", "changes", "do", "it", "mr", "now", "perform", "please", "pr", "run",
        "start", "thank", "thanks", "the", "this", "with", "you"
    ];

    private static readonly HashSet<string> RecheckObjects =
    [
        "all", "bot", "comments", "discussions", "earlier", "existing", "findings", "issues", "of", "old", "open",
        "previous", "prior", "the", "threads", "your"
    ];

    private static readonly HashSet<string> WholeMergeRequestWords =
    [
        "all", "change", "changes", "complete", "diff", "entire", "everything", "full", "it", "merge", "mr", "of", "pr",
        "pull", "request", "the", "this", "whole"
    ];

    /// <summary>Words after "review of" that point to another scope or a condition instead of an area.</summary>
    private static readonly HashSet<string> AmbiguousAreaWords =
    [
        "but", "comments", "discussions", "earlier", "except", "excluding", "findings", "fresh", "last", "latest", "new",
        "newest", "not", "old", "previous", "prior", "recent", "since", "status", "threads", "without"
    ];

    private readonly string _text;
    private readonly AddressedComment _comment;
    private readonly List<PhraseToken> _tokens;
    private int _index;
    private bool _isReview;
    private bool _expectsArea;
    private ReviewDepth? _depth;
    private ReviewScopeKind? _scope;
    private string? _focus;
    private string? _problem;

    private ReviewPhraseParser(string text, AddressedComment comment)
    {
        _text = text;
        _comment = comment;
        _tokens = Tokenize(text);
    }

    private bool HasMore => _index < _tokens.Count;
    private string Current => _tokens[_index].Word;

    /// <summary>Returns null when the text is not a plain review phrase.</summary>
    public static ReviewCommand? Parse(string text, AddressedComment comment) =>
        new ReviewPhraseParser(text, comment).Parse();

    private ReviewCommand? Parse()
    {
        while (HasMore && _problem is null)
        {
            if (!TryReadPart())
            {
                return null;
            }
        }

        if (_expectsArea)
        {
            _problem ??= FocusMissing;
        }

        if (_problem is not null)
        {
            return CommandParser.Unclear(_comment, _problem);
        }

        return _isReview ? CommandParser.Review(_comment, CreateRequest()) : null;
    }

    private ReviewRequest CreateRequest() => new(
        _depth ?? ReviewDepth.General,
        new ReviewScope(_scope ?? ReviewScopeKind.Full, _focus),
        _comment.Fresh);

    private bool TryReadPart()
    {
        if (TryReadInDepth())
        {
            return true;
        }

        switch (Current)
        {
            case "fresh":
                _problem = FreshMisplaced;
                return true;
            case "general":
                return Accept(() => SetDepth(ReviewDepth.General));
            case "deep":
                return Accept(() => SetDepth(ReviewDepth.InDepth));
            case "incremental" or "incrementally":
                return Accept(() => SetScope(ReviewScopeKind.Incremental));
            case "recheck" or "re-check":
                return Accept(ReadRecheck);
            case "full":
                return Accept(() => SetScope(ReviewScopeKind.Full));
            case "focus":
                return Accept(ReadFocus);
            case "focused" or "focusing":
                return Accept(() => _expectsArea = true);
            case "review" or "re-review":
                return Accept(() => { }) && TryReadReviewObject();
            default:
                return TryReadExpectedArea() || TrySkipFiller();
        }
    }

    /// <summary>Consumes the current word, which shows that the phrase asks for a review.</summary>
    private bool Accept(Action apply)
    {
        _index++;
        _isReview = true;
        apply();
        return true;
    }

    private bool TryReadInDepth()
    {
        int length = Current switch
        {
            "in-depth" or "indepth" or "in_depth" => 1,
            "in" when Next() == "depth" => 2,
            _ => 0
        };
        if (length == 0)
        {
            return false;
        }

        _index += length;
        _isReview = true;
        SetDepth(ReviewDepth.InDepth);
        return true;
    }

    private void ReadRecheck()
    {
        SetScope(ReviewScopeKind.Recheck);
        while (HasMore && RecheckObjects.Contains(Current))
        {
            _index++;
        }
    }

    /// <summary>Reads "focus src/Api", "focus on src/Api" and "focus in-depth src/Api".</summary>
    private void ReadFocus()
    {
        if (HasMore)
        {
            TryReadInDepth();
        }

        if (HasMore && Current == "on")
        {
            _index++;
        }

        ReadArea();
    }

    /// <summary>Reads the area of "focused on src/Api", "focused review of src/Api" and "focused src/Api".</summary>
    private bool TryReadExpectedArea()
    {
        if (!_expectsArea)
        {
            return false;
        }

        if (Current is "on" or "of" or "for")
        {
            _index++;
            ReadArea();
            return true;
        }

        if (Current.AsSpan().IndexOfAny(@"/\.*") < 0)
        {
            return false;
        }

        ReadArea();
        return true;
    }

    /// <summary>Reads what follows "review": "of the full MR", "of an area", "only an area", or nothing.</summary>
    private bool TryReadReviewObject()
    {
        if (!HasMore || _expectsArea || Current is not ("of" or "for" or "on" or "only"))
        {
            return true;
        }

        _index++;
        if (!HasMore
            || _text.Contains('?')
            || _tokens.Skip(_index).Any(token => AmbiguousAreaWords.Contains(token.Word)))
        {
            return false;
        }

        ReadArea();
        return true;
    }

    private bool TrySkipFiller()
    {
        if (Current is "merge" or "pull" && Next() == "request")
        {
            _index += 2;
            return true;
        }

        if (Current is "whole" or "entire" or "complete")
        {
            _index++;
            SetScope(ReviewScopeKind.Full);
            return true;
        }

        if (!Fillers.Contains(Current))
        {
            return false;
        }

        _index++;
        return true;
    }

    /// <summary>Takes the rest of the phrase as the area. A depth at its end still counts as a depth.</summary>
    private void ReadArea()
    {
        string area = HasMore ? _text[_tokens[_index].Start..] : string.Empty;
        _index = _tokens.Count;
        _expectsArea = false;
        Match depth = TrailingDepth().Match(area);
        if (depth.Success)
        {
            area = area[..depth.Index];
            SetDepth(ReviewDepth.InDepth);
        }

        SetArea(area.Trim().TrimEnd('.', ',', ';', ':', '!', '?').TrimEnd());
    }

    private void SetArea(string area)
    {
        List<PhraseToken> words = Tokenize(area);
        if (words.Count == 0)
        {
            _problem ??= FocusMissing;
        }
        else if (words.All(token => WholeMergeRequestWords.Contains(token.Word)))
        {
            SetScope(ReviewScopeKind.Full);
        }
        else if (words.Count == 2 && words[1].Word == "fresh")
        {
            _problem ??= FreshMisplaced;
        }
        else if (area.Length > MaxFocusLength)
        {
            _problem ??= FocusTooLong;
        }
        else
        {
            SetScope(ReviewScopeKind.Focused);
            _focus = area;
        }
    }

    private void SetDepth(ReviewDepth depth)
    {
        if (_depth is not null && _depth != depth)
        {
            _problem ??= OneDepth;
        }

        _depth = depth;
    }

    private void SetScope(ReviewScopeKind scope)
    {
        if (_scope is not null && _scope != scope)
        {
            _problem ??= OneScope;
        }

        _scope = scope;
    }

    private string? Next() => _index + 1 < _tokens.Count ? _tokens[_index + 1].Word : null;

    private static List<PhraseToken> Tokenize(string text) =>
        Token().Matches(text)
            .Select(match => new PhraseToken(NormalizeWord(match.Value), match.Index))
            .Where(token => token.Word.Length > 0)
            .ToList();

    /// <summary>Lowercases the word, removes punctuation around it and replaces the non-breaking hyphen.</summary>
    private static string NormalizeWord(string value) =>
        value.Trim('.', ':', '!', '?', '(', ')', '"', '\'', '-', '–', '—').Replace('\u2011', '-').ToLowerInvariant();

    [GeneratedRegex(@"[^\s,;]+")]
    private static partial Regex Token();

    [GeneratedRegex(
        @"(?:^|[\s,;(]+)(?:(?:and|with)\s+)?in[-\u2011_ ]?depth[\s).,;!?]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingDepth();
}
