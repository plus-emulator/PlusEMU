using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Newcomers.Gifts;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

/// <summary>What a guide can do in the room.</summary>
public interface INewcomerGuideStage
{
    void Say(string text);

    void Point(string element);

    void Follow(string link);

    void ShowMenu(IReadOnlyList<BotSkill> rows, bool open);

    /// <summary>The open gifts of a step, or null when there is nothing to take.</summary>
    NewcomerGiftStep? FindGifts(int day, int step);

    /// <summary>Lets the player take a gift of the step, in the gift window or in the menu of the guide.</summary>
    void OfferGifts(NewcomerGiftStep gifts, bool inWindow);

    /// <summary>Stores the day, step and line of the journey.</summary>
    void Save();

    /// <summary>The script of the day is over.</summary>
    void EndDay();
}

/// <summary>Plays the script of one day to one player, from the line the player has reached.</summary>
public sealed class NewcomerGuideVisit(NewcomerGuideDay script, NewcomerJourney journey, INewcomerGuideStage stage)
{
    public const int TicksPerSecond = 2;

    private const string HelpBubbles = "helpBubble/";
    private const string ProceedLabel = "${generic.proceed}";

    private static readonly BotSkill NoPickUp = new(BotSkill.NoPickUp);
    private static readonly BotSkill[] GoOnMenu = [ProceedRow("", 1), NoPickUp];

    private enum Wait
    {
        None,
        Choice,
        Gift,
        Bubbles,
    }

    private readonly Lock _sync = new();
    private readonly Queue<NewcomerGuideLine> _greeting = new(IsUnderway(script, journey) ? script.Greeting : []);
    private Wait _wait;
    private NewcomerGiftStep? _gifts;
    private int _pause;
    private bool _points;
    private bool _isOver;

    /// <summary>One step of the room clock.</summary>
    public void Tick()
    {
        lock (_sync) {
            if (_wait != Wait.None || _pause > 0 && --_pause > 0) {
                return;
            }

            while (!_isOver && _wait == Wait.None && _pause == 0) {
                PlayNext();
            }
        }
    }

    /// <summary>The player picked a row of the menu. Returns the gift to hand over, or null.</summary>
    public NewcomerGiftChoice? Choose(short skill, string data)
    {
        var number = data.Length == 0 ? 1 : int.TryParse(data, out var parsed) ? parsed : 0;

        if (skill != BotSkill.Proceed || number < 1) {
            return null;
        }

        lock (_sync) {
            switch (_wait) {
                case Wait.Choice when Current is { } step && number <= step.Choices.Count && step.Choices[number - 1] is { Kind: NewcomerChoiceKind.Proceed } choice:
                    _wait = Wait.None;
                    stage.ShowMenu([NoPickUp], false);
                    GoTo(choice.NextStep is { } next ? script.Steps.FirstOrDefault(step => step.Step == next) : After(step.Step));

                    return null;
                case Wait.Gift when _gifts is { } gifts && IsInWindow(gifts):
                    stage.OfferGifts(gifts, true);

                    return null;
                case Wait.Gift when _gifts is { } gifts && number <= gifts.Gifts.Count:
                    return new(gifts.Day, gifts.Step, number - 1);
                case Wait.Bubbles:
                    Release();

                    return null;
                default:
                    return null;
            }
        }
    }

    /// <summary>The player closed the last help bubble.</summary>
    public void BubblesClosed()
    {
        lock (_sync) {
            if (_wait == Wait.Bubbles) {
                Release();
            }
        }
    }

    /// <summary>Goes on after the gift of the current step, when it was taken.</summary>
    public void GiftsTaken()
    {
        lock (_sync) {
            if (_wait == Wait.Gift && stage.FindGifts(journey.Day, journey.Step) == null) {
                Release();
            }
        }
    }

    private NewcomerGuideStep? Current => script.Steps.FirstOrDefault(step => step.Step == journey.Step);

    private static bool IsUnderway(NewcomerGuideDay script, NewcomerJourney journey) => journey.Line > 0 || script.Steps.Count > 0 && journey.Step > script.Steps[0].Step;

    private static bool IsInWindow(NewcomerGiftStep gifts) => gifts.Gifts.Any(gift => gift.MenuText.Length == 0);

    private NewcomerGuideStep? After(int step) => script.Steps.FirstOrDefault(other => other.Step > step);

    private void PlayNext()
    {
        if (_greeting.TryDequeue(out var greeting)) {
            stage.Say(greeting.Text);
            Pause(greeting);
        }
        else if (Current is not { } step) {
            GoTo(After(journey.Step));
        }
        else if (journey.Line < step.Lines.Count) {
            Play(step.Lines[journey.Line]);
        }
        else if (step.Choices.Count == 0) {
            GoTo(After(step.Step));
        }
        else {
            _wait = Wait.Choice;
            stage.ShowMenu([.. step.Choices.Select(Row), NoPickUp], true);
        }
    }

    private void Play(NewcomerGuideLine line)
    {
        switch (line.Kind) {
            case NewcomerLineKind.Gift:
                PlayGift();

                return;
            case NewcomerLineKind.Link when line.Text.StartsWith(HelpBubbles, StringComparison.Ordinal):
                _wait = Wait.Bubbles;
                stage.Follow(line.Text);
                stage.ShowMenu(GoOnMenu, false);

                return;
            case NewcomerLineKind.Link:
                stage.Follow(line.Text);
                break;
            case NewcomerLineKind.Point:
                _points = line.Text.Length > 0;
                stage.Point(line.Text);
                break;
            default:
                stage.Say(line.Text);
                break;
        }

        journey.Line++;
        Pause(line);
    }

    private void PlayGift()
    {
        _gifts = stage.FindGifts(journey.Day, journey.Step);

        if (_gifts == null) {
            journey.Line++;

            return;
        }

        _wait = Wait.Gift;
        var inWindow = IsInWindow(_gifts);
        stage.OfferGifts(_gifts, inWindow);
        stage.ShowMenu(inWindow ? GoOnMenu : [.. _gifts.Gifts.Select((gift, index) => ProceedRow(gift.MenuText, index + 1)), NoPickUp], !inWindow);
    }

    private void Release()
    {
        _wait = Wait.None;
        _gifts = null;
        journey.Line++;
        stage.ShowMenu([NoPickUp], false);
    }

    private void GoTo(NewcomerGuideStep? step)
    {
        if (_points) {
            _points = false;
            stage.Point("");
        }

        if (step == null) {
            _isOver = true;
            stage.EndDay();

            return;
        }

        journey.Step = step.Step;
        journey.Line = 0;
        stage.Save();
    }

    private void Pause(NewcomerGuideLine line) => _pause = Math.Max(0, line.PauseSeconds) * TicksPerSecond;

    private static BotSkill Row(NewcomerGuideChoice choice, int index) => choice.Kind switch
    {
        NewcomerChoiceKind.Tour => new(BotSkill.Tour),
        NewcomerChoiceKind.Link => new(BotSkill.Link, $"{Label(choice.Label)},{choice.Link}"),
        _ => ProceedRow(choice.Label, index + 1),
    };

    private static BotSkill ProceedRow(string label, int number) => new(BotSkill.Proceed, $"{(label.Length == 0 ? ProceedLabel : Label(label))},{number}");

    // The client splits the text and the value of a row at the comma.
    private static string Label(string text) => text.Replace(",", "");
}
