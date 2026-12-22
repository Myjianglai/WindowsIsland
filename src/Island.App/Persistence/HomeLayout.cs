using System;
using System.Collections.Generic;
using System.Linq;

namespace Island.App.Persistence;

internal enum HomeCard { Clock, Weather, System, Countdown, Focus, Year, Battery, Network, Jira, Water }
internal sealed record HomeCardPreference(HomeCard Card, bool Enabled);
internal record struct HomeSlot(HomeCard Card, int Column, int Row, int Width, int Height);

internal static class HomeLayout
{
    internal static HomeCardPreference[] Normalize(HomeCardPreference[]? entries) =>
        (entries ?? []).Where(x => x != null && Enum.IsDefined(x.Card))
            .Concat(Enum.GetValues<HomeCard>().Select(card => new HomeCardPreference(card, true)))
            .DistinctBy(x => x.Card).ToArray();

    // The clock occupies two rows. Keep both rows packed on either side of it.
    internal static HomeSlot[] Arrange(HomeCardPreference[] entries, bool weatherAvailable)
    {
        var visible = entries.Where(x => x.Enabled && (x.Card != HomeCard.Weather || weatherAvailable))
            .Select(x => x.Card).ToList();
        int clock = visible.IndexOf(HomeCard.Clock);
        visible.Remove(HomeCard.Clock);
        var slots = new List<HomeSlot>();
        int columns = (visible.Count + 1) / 2;
        bool hasClock = clock >= 0;
        int left = hasClock ? Math.Min(clock, columns) : 0;
        int right = columns - left;
        bool odd = visible.Count % 2 != 0;
        // Divide the longer side equally among the remaining cards in the second row.
        int divisor = odd ? Math.Max(1, Math.Max(left, right) - 1) : 1;
        int unit = 2 * divisor;
        int clockWidth = hasClock ? (columns == 5 ? 3 : 4) * divisor : 0;
        if (hasClock) slots.Add(new(HomeCard.Clock, left * unit, 0, clockWidth, 2));
        if (visible.Count == 0) return slots.ToArray();
        if (odd && Math.Max(left, right) == 1)
        {
            for (int i = 0; i < columns; i++)
                slots.Add(new(visible[i], i < left ? 0 : left * unit + clockWidth, 0, unit, i == columns - 1 ? 2 : 1));
            if (columns == 2) slots.Add(new(visible[2], 0, 1, unit, 1));
            return slots.ToArray();
        }
        int index = 0;
        for (int row = 0; row < 2; row++)
        {
            bool shorter = odd && row == 1;
            AddSide(0, left, shorter && left > right);
            AddSide(left * unit + clockWidth, right, shorter && right >= left);

            void AddSide(int start, int size, bool distribute)
            {
                int count = distribute ? size - 1 : size;
                if (count == 0) return;
                int width = size * unit / count;
                for (int i = 0; i < count; i++)
                    slots.Add(new(visible[index++], start + i * width, row, width, 1));
            }
        }
        return slots.ToArray();
    }
}
