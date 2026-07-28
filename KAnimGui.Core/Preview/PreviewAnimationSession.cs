using KanimLib;

namespace KAnimGui.Core.Preview;

/// <summary>
/// UI-neutral animation selection state used by the previewer.
/// </summary>
public sealed class PreviewAnimationSession
{
    private readonly HashSet<int> selectedElementIndices = new();
    private int primaryElementIndex = -1;

    public KAnimBank? CurrentBank { get; private set; }
    public int CurrentFrameIndex { get; private set; } = -1;
    public int SelectedElementIndex => primaryElementIndex;
    public IReadOnlyCollection<int> SelectedElementIndices => selectedElementIndices;

    public KAnimFrame? CurrentFrame =>
        CurrentBank != null && CurrentFrameIndex >= 0 && CurrentFrameIndex < CurrentBank.Frames.Count
            ? CurrentBank.Frames[CurrentFrameIndex]
            : null;

    public void Reset()
    {
        CurrentBank = null;
        CurrentFrameIndex = -1;
        ClearElementSelection();
    }

    public void SelectBank(KAnimBank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        CurrentBank = bank;
        CurrentFrameIndex = bank.Frames.Count > 0 ? 0 : -1;
        ClearElementSelection();
    }

    public bool SelectFrame(int frameIndex)
    {
        if (CurrentBank == null || CurrentBank.Frames.Count == 0)
        {
            return false;
        }

        CurrentFrameIndex = Math.Clamp(frameIndex, 0, CurrentBank.Frames.Count - 1);
        ClearElementSelection();
        return true;
    }

    public bool EnsureCurrentFrame()
    {
        if (CurrentBank == null || CurrentBank.Frames.Count == 0)
        {
            CurrentFrameIndex = -1;
            return false;
        }

        CurrentFrameIndex = Math.Clamp(CurrentFrameIndex, 0, CurrentBank.Frames.Count - 1);
        return true;
    }

    public int StepFrame(int delta)
    {
        if (CurrentBank == null || CurrentBank.Frames.Count == 0)
        {
            return -1;
        }

        CurrentFrameIndex = (CurrentFrameIndex + delta) % CurrentBank.Frames.Count;
        if (CurrentFrameIndex < 0)
        {
            CurrentFrameIndex += CurrentBank.Frames.Count;
        }

        ClearElementSelection();
        return CurrentFrameIndex;
    }

    public void SelectElement(int elementIndex)
    {
        selectedElementIndices.Clear();
        if (elementIndex >= 0)
        {
            selectedElementIndices.Add(elementIndex);
        }

        primaryElementIndex = elementIndex >= 0 ? elementIndex : -1;
    }

    public void ToggleElement(int elementIndex)
    {
        if (elementIndex < 0)
        {
            return;
        }

        if (!selectedElementIndices.Remove(elementIndex))
        {
            selectedElementIndices.Add(elementIndex);
            primaryElementIndex = elementIndex;
        }
        else if (primaryElementIndex == elementIndex)
        {
            primaryElementIndex = selectedElementIndices.Count == 0
                ? -1
                : selectedElementIndices.First();
        }
    }

    public void SelectElements(IEnumerable<int> elementIndices)
    {
        ArgumentNullException.ThrowIfNull(elementIndices);
        selectedElementIndices.Clear();
        foreach (int elementIndex in elementIndices.Where(index => index >= 0))
        {
            selectedElementIndices.Add(elementIndex);
        }

        primaryElementIndex = selectedElementIndices.Count == 0
            ? -1
            : selectedElementIndices.First();
    }

    public void ClearElementSelection()
    {
        selectedElementIndices.Clear();
        primaryElementIndex = -1;
    }

    public static int GetPreferredBankIndex(IReadOnlyList<KAnimBank>? banks)
    {
        if (banks == null || banks.Count == 0)
        {
            return -1;
        }

        string[] preferredNames = ["working_loop", "on", "idle", "off", "working_pre"];
        foreach (string preferredName in preferredNames)
        {
            for (int index = 0; index < banks.Count; index++)
            {
                if (string.Equals(banks[index].Name, preferredName, StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }
        }

        int bestIndex = 0;
        int bestElementCount = -1;
        for (int index = 0; index < banks.Count; index++)
        {
            int elementCount = banks[index].Frames.Count > 0 ? banks[index].Frames[0].Elements.Count : 0;
            if (elementCount > bestElementCount)
            {
                bestIndex = index;
                bestElementCount = elementCount;
            }
        }

        return bestIndex;
    }
}
