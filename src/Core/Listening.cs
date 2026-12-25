namespace TVS.Core;

// The take numbers are scoped to one immutable translation revision.
public sealed record TakePair(Guid Revision, int First, int Second);
public sealed record PairHistory(TakePair Pair, bool Answered);
public sealed record FirstAnswer(bool Understood, string Response);
public sealed record TakeReview(int Take, double? Gain = null, FirstAnswer? Answer = null,
    int Words = 0, int Clarity = 0, int Character = 0, int Timing = 0, int Replay = 0)
{
    public int[] Scores() => [Words, Clarity, Character, Timing, Replay];

    public TakeReview Rate(int index, int score)
    {
        if (score is < 1 or > 5) throw new InvalidDataException();
        return index switch
        {
            0 => this with { Words = score },
            1 => this with { Clarity = score },
            2 => this with { Character = score },
            3 => this with { Timing = score },
            4 => this with { Replay = score },
            _ => throw new InvalidDataException()
        };
    }
}

public abstract record ReviewChange;
public sealed record Listen(int Slot, double Gain) : ReviewChange;
public sealed record OutputUnavailable(int Slot) : ReviewChange;
public sealed record Answer(int Slot, bool Understood, string Response) : ReviewChange;
public sealed record Rate(int Slot, int Criterion, int Score) : ReviewChange;
public sealed record Prefer(int Slot) : ReviewChange;
public sealed record Finish : ReviewChange;

public sealed record ListeningSession(Guid Id, TakeReview Left, TakeReview Right,
    int? Favorite = null, bool Completed = false, int Version = 0)
{
    public TakeReview At(int slot) => slot switch
    {
        1 => Left, 2 => Right, _ => throw new InvalidDataException()
    };

    public bool Answered() => Left.Answer != null && Right.Answer != null;
    public bool CanFinish() => !Completed && Answered() &&
        Left.Scores().Concat(Right.Scores()).All(score => score is >= 1 and <= 5) &&
        (Favorite != null || (Left.Answer!.Understood == false && Right.Answer!.Understood == false));

    public ListeningSession Apply(ReviewChange change)
    {
        if (Completed) throw new InvalidDataException();
        ListeningSession Replace(int slot, TakeReview take) =>
            slot == 1 ? this with { Left = take } : this with { Right = take };

        // Reserve first playback before opening the device. Even a restart cannot allow a second listen.
        var next = change switch
        {
            Listen(var slot, var gain) when At(slot).Gain == null && double.IsFinite(gain) && gain > 0 &&
                (Left.Gain == null || Left.Answer != null) && (Right.Gain == null || Right.Answer != null)
                => Replace(slot, At(slot) with { Gain = gain }),
            OutputUnavailable(var slot) when At(slot) is { Gain: not null, Answer: null }
                => Replace(slot, At(slot) with { Gain = null }),
            Answer(var slot, var understood, var response) when At(slot) is { Gain: not null, Answer: null }
                && response.Length <= 500 && (!understood || !string.IsNullOrWhiteSpace(response))
                => Replace(slot, At(slot) with { Answer = new(understood, response.Trim()) }),
            Rate(var slot, var criterion, var score) when Answered()
                => Replace(slot, At(slot).Rate(criterion, score)),
            Prefer(var slot) when Answered() && At(slot).Answer!.Understood
                => this with { Favorite = At(slot).Take },
            Finish when CanFinish() => this with { Completed = true },
            _ => throw new InvalidDataException()
        };
        return next with { Version = Version + 1 };
    }
}

public sealed record TakeSource(int Take, string Origin, string? Profile);
