namespace KeymapNavi.Macro;

internal sealed class InputRecording
{
    const byte Escape = 41, Enter = 40;
    readonly Dictionary<byte, (int Index, string? Source)> held = [];
    readonly List<Step> steps = [];
    public IReadOnlyList<Step> Steps => steps;

    public bool CompletesChord(byte code) => code switch
    {
        Enter or 88 => held.ContainsKey(Escape),
        Escape => held.ContainsKey(Enter) || held.ContainsKey(88),
        _ => false
    };

    public void Finish()
    {
        // Keep standalone taps. Only discard keys still held for the closing chord.
        var discard = new List<int>();
        foreach (byte code in new byte[] { Escape, Enter, 88 })
            if (held.Remove(code, out var item)) discard.Add(item.Index);
        ReleaseAll();
        foreach (int index in discard.OrderDescending()) steps.RemoveAt(index);
    }

    public void Press(byte code, string? source = null)
    {
        if (held.ContainsKey(code)) return;
        held.Add(code, (steps.Count, source));
        steps.Add(Step.Key(2, code, source));
    }

    public void Release(byte code)
    {
        if (!held.Remove(code, out var item)) return;
        if (item.Index == steps.Count - 1)
            steps[item.Index] = Step.Key(1, code, item.Source);
        else
            steps.Add(Step.Key(3, code, item.Source));
    }

    public void ReleaseAll()
    {
        foreach (var code in held.Keys.Reverse().ToArray()) Release(code);
    }
}
