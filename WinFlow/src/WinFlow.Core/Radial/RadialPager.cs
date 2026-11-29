namespace WinFlow.Core.Radial;

/// <summary>What a segment on the current page stands for.</summary>
public enum SlotKind { Item, More, Back }

public readonly record struct PagerSlot<T>(SlotKind Kind, T? Item);

/// <summary>
/// MacFlow's paging for long menus: at most <c>maxVisible</c> segments; the
/// first page shows maxVisible−1 items plus MORE, later pages maxVisible−1
/// items plus MORE or BACK. Holding on MORE/BACK flips the page. After a
/// flip the pager is locked until the pointer moves to a normal segment or
/// the centre, so pages never ping-pong under a resting pointer.
/// </summary>
public sealed class RadialPager<T>
{
    private readonly IReadOnlyList<T> items;
    private readonly int maxVisible;

    public RadialPager(IReadOnlyList<T> items, int maxVisible = 8)
    {
        this.items = items;
        this.maxVisible = Math.Max(3, maxVisible);
    }

    public int Page { get; private set; }
    public bool Locked { get; private set; }
    public bool HasPages => items.Count > maxVisible;
    public int PageCount => HasPages ? 1 + (int)Math.Ceiling((items.Count - (maxVisible - 1)) / (double)(maxVisible - 1)) : 1;

    public IReadOnlyList<PagerSlot<T>> Slots
    {
        get
        {
            if (!HasPages) return items.Select(i => new PagerSlot<T>(SlotKind.Item, i)).ToList();
            var perPage = maxVisible - 1;
            var start = Page * perPage;
            var slots = items.Skip(start).Take(perPage).Select(i => new PagerSlot<T>(SlotKind.Item, i)).ToList();
            var hasNext = start + perPage < items.Count;
            slots.Add(new PagerSlot<T>(hasNext ? SlotKind.More : SlotKind.Back, default));
            return slots;
        }
    }

    /// <summary>
    /// Pointer is over slot <paramref name="index"/> (−1 = centre/outside).
    /// Returns true when a hold timer should start (unlocked MORE/BACK).
    /// </summary>
    public bool Hover(int index)
    {
        var slots = Slots;
        var kind = index >= 0 && index < slots.Count ? slots[index].Kind : (SlotKind?)null;
        if (Locked && kind is not (SlotKind.More or SlotKind.Back)) Locked = false;   // re-armed
        return !Locked && kind is SlotKind.More or SlotKind.Back;
    }

    /// <summary>The hold timer elapsed (or MORE/BACK received a drop): flip and lock.</summary>
    public void Activate(int index)
    {
        var slots = Slots;
        if (index < 0 || index >= slots.Count) return;
        switch (slots[index].Kind)
        {
            case SlotKind.More: Page++; break;
            case SlotKind.Back: Page = 0; break;
            default: return;
        }
        Locked = true;
    }
}
