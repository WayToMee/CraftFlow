#nullable enable
using System;
using System.Collections.Generic;
using Terraria.ModLoader;
using CraftFlow.Common.Configs;

namespace CraftFlow.Core.Indexing;

public enum ItemSortMode : byte
{
    DefaultId = 0,
    RarityDesc = 1,
    DamageDesc = 2,
    DefenseDesc = 3,
    NameAsc = 4
}

public readonly struct SearchFilterState : IEquatable<SearchFilterState>
{
    public readonly string RawQuery;
    public readonly ItemCategoryFlags CategoryMask;
    public readonly string ModFilterLower;
    public readonly bool OnlyCraftableNow;
    public readonly bool OnlyOwnedInStorage;
    public readonly bool HideDecorInCraftable;
    public readonly int CustomDamageClassType;
    public readonly ItemSortMode SortMode;

    public SearchFilterState(
        string rawQuery,
        ItemCategoryFlags categoryMask,
        string modFilterLower,
        bool onlyCraftableNow,
        bool onlyOwnedInStorage = false,
        bool hideDecorInCraftable = false,
        int customDamageClassType = -1,
        ItemSortMode sortMode = ItemSortMode.DefaultId)
    {
        RawQuery = rawQuery ?? string.Empty;
        CategoryMask = categoryMask;
        ModFilterLower = modFilterLower ?? string.Empty;
        OnlyCraftableNow = onlyCraftableNow;
        OnlyOwnedInStorage = onlyOwnedInStorage;
        HideDecorInCraftable = hideDecorInCraftable;
        CustomDamageClassType = customDamageClassType;
        SortMode = sortMode;
    }

    public bool Equals(SearchFilterState other)
        => string.Equals(RawQuery, other.RawQuery, StringComparison.Ordinal)
           && CategoryMask == other.CategoryMask
           && string.Equals(ModFilterLower, other.ModFilterLower, StringComparison.Ordinal)
           && OnlyCraftableNow == other.OnlyCraftableNow
           && OnlyOwnedInStorage == other.OnlyOwnedInStorage
           && HideDecorInCraftable == other.HideDecorInCraftable
           && CustomDamageClassType == other.CustomDamageClassType
           && SortMode == other.SortMode;

    public override bool Equals(object? obj) => obj is SearchFilterState other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(
            RawQuery,
            CategoryMask,
            ModFilterLower,
            OnlyCraftableNow,
            OnlyOwnedInStorage,
            HideDecorInCraftable,
            CustomDamageClassType,
            SortMode);
}

public static class SearchEngine
{
    private readonly struct ScoredItem
    {
        public readonly IndexedItemEntry Entry;
        public readonly int Score;

        public ScoredItem(IndexedItemEntry entry, int score)
        {
            Entry = entry;
            Score = score;
        }
    }

    private static readonly Dictionary<char, char> _enToRu = new(68);
    private static readonly Dictionary<char, char> _ruToEn = new(68);
    private static readonly List<ScoredItem> _scoredBuffer = new(8192);
    private static readonly List<IndexedItemEntry> _unscoredSortBuffer = new(8192);
    private static readonly List<string> _nameTokens = new(12);
    private static readonly List<string> _modFilters = new(4);
    private static readonly List<string> _tooltipFilters = new(4);
    private static readonly List<string> _stationFilters = new(4);

    public static void Clear()
    {
        _scoredBuffer.Clear();
        _unscoredSortBuffer.Clear();
        _nameTokens.Clear();
        _modFilters.Clear();
        _tooltipFilters.Clear();
        _stationFilters.Clear();
    }

    static SearchEngine()
    {
        const string qwerty = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
        const string jcuken = "йцукенгшщзхъфывапролджэячсмитьбюё";

        for (int i = 0; i < qwerty.Length; i++)
        {
            char en = qwerty[i];
            char ru = jcuken[i];
            _enToRu[en] = ru;
            _ruToEn[ru] = en;
        }
    }

    public static void ExecuteSearch(
        in SearchFilterState state,
        HashSet<int>? craftableItemIds,
        List<int> resultsOut,
        HashSet<int>? ownedItemIds = null)
    {
        resultsOut.Clear();
        if (!RecipeIndex.IsBuilt)
            return;

        bool enableFuzzy = true;
        bool enableLayoutFallback = true;
        try
        {
            ClientConfig cfg = ClientConfig.Instance;
            enableFuzzy = cfg.EnableFuzzySearch;
            enableLayoutFallback = cfg.EnableKeyboardLayoutFallback;
        }
        catch
        {
        }

        ParseQueryTokens(state.RawQuery);

        if (_tooltipFilters.Count > 0)
        {
            RecipeIndex.EnsureTooltipsIndexed();
        }

        DamageClass? customDc = null;
        if (state.CustomDamageClassType >= 0)
        {
            IReadOnlyList<DiscoveredWeaponClass> modClasses = RecipeIndex.ModdedWeaponClasses;
            for (int i = 0; i < modClasses.Count; i++)
            {
                if (modClasses[i].DamageClassType == state.CustomDamageClassType)
                {
                    customDc = modClasses[i].Instance;
                    break;
                }
            }
        }

        string freeNameQuery = JoinNameTokens(_nameTokens);
        string altLayoutQuery = enableLayoutFallback && freeNameQuery.Length > 0
            ? SwapKeyboardLayout(freeNameQuery)
            : string.Empty;
        if (string.Equals(altLayoutQuery, freeNameQuery, StringComparison.Ordinal))
            altLayoutQuery = string.Empty;

        bool hasNameQuery = freeNameQuery.Length > 0;
        bool needsCustomSort = !hasNameQuery && (state.SortMode != ItemSortMode.DefaultId || state.OnlyCraftableNow);

        _scoredBuffer.Clear();
        _unscoredSortBuffer.Clear();

        IReadOnlyList<IndexedItemEntry> allItems = RecipeIndex.AllItems;
        for (int i = 0; i < allItems.Count; i++)
        {
            IndexedItemEntry item = allItems[i];

            // 1. Category mask filter
            if (state.CategoryMask != ItemCategoryFlags.None &&
                (item.Categories & state.CategoryMask) != state.CategoryMask)
            {
                continue;
            }

            // 1b. Modded DamageClass filter
            if (customDc != null)
            {
                if (item.SampleItem == null || !item.SampleItem.CountsAsClass(customDc))
                    continue;
            }

            // 2. Explicit UI mod filter
            if (!string.IsNullOrEmpty(state.ModFilterLower) &&
                !string.Equals(item.ModNameLower, state.ModFilterLower, StringComparison.Ordinal))
            {
                continue;
            }

            // 3. Craftable-now filter (+ optional No-Junk wall/decor exclusion)
            if (state.OnlyCraftableNow)
            {
                if (craftableItemIds == null || !craftableItemIds.Contains(item.ItemId))
                    continue;
                if (state.HideDecorInCraftable && item.IsWallOrBasicDecor)
                    continue;
            }

            // 3b. Owned / In-Storage filter
            if (state.OnlyOwnedInStorage)
            {
                if (ownedItemIds == null || !ownedItemIds.Contains(item.ItemId))
                    continue;
            }

            // 4. @mod, #tooltip, $station prefixes
            if (!MatchesModPrefixes(item) || !MatchesTooltipPrefixes(item) || !MatchesStationPrefixes(item))
                continue;

            // 5. Name / fuzzy matching
            if (!hasNameQuery)
            {
                if (needsCustomSort)
                    _unscoredSortBuffer.Add(item);
                else
                    resultsOut.Add(item.ItemId);
                continue;
            }

            int score = ScoreItemAgainstQuery(item, freeNameQuery, enableFuzzy);
            if (altLayoutQuery.Length > 0)
            {
                int altScore = ScoreItemAgainstQuery(item, altLayoutQuery, enableFuzzy);
                if (altScore - 15 > score)
                    score = altScore - 15;
            }

            if (score > 0)
            {
                _scoredBuffer.Add(new ScoredItem(item, score));
            }
        }

        if (hasNameQuery)
        {
            ItemSortMode sortMode = state.SortMode;
            _scoredBuffer.Sort((a, b) =>
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0)
                    return cmp;
                return CompareEntriesBySortMode(a.Entry, b.Entry, sortMode, false);
            });

            for (int i = 0; i < _scoredBuffer.Count; i++)
            {
                resultsOut.Add(_scoredBuffer[i].Entry.ItemId);
            }
        }
        else if (needsCustomSort)
        {
            ItemSortMode sortMode = state.SortMode;
            bool smartCraftableBoost = state.OnlyCraftableNow && sortMode == ItemSortMode.DefaultId;

            _unscoredSortBuffer.Sort((a, b) => CompareEntriesBySortMode(a, b, sortMode, smartCraftableBoost));

            for (int i = 0; i < _unscoredSortBuffer.Count; i++)
            {
                resultsOut.Add(_unscoredSortBuffer[i].ItemId);
            }
        }
    }

    private static int CompareEntriesBySortMode(IndexedItemEntry a, IndexedItemEntry b, ItemSortMode mode, bool smartCraftableBoost)
    {
        if (smartCraftableBoost)
        {
            // Push walls/platforms/basic decor below gear, potions, stations, and rare items!
            int decorCmp = a.IsWallOrBasicDecor.CompareTo(b.IsWallOrBasicDecor);
            if (decorCmp != 0)
                return decorCmp;

            int gearA = GetCraftablePriorityTier(a);
            int gearB = GetCraftablePriorityTier(b);
            if (gearA != gearB)
                return gearB.CompareTo(gearA);

            int rareCmp = b.Rarity.CompareTo(a.Rarity);
            if (rareCmp != 0)
                return rareCmp;
        }

        switch (mode)
        {
            case ItemSortMode.RarityDesc:
            {
                int c = b.Rarity.CompareTo(a.Rarity);
                if (c != 0) return c;
                c = b.ValueCopper.CompareTo(a.ValueCopper);
                return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
            }

            case ItemSortMode.DamageDesc:
            {
                int c = b.Damage.CompareTo(a.Damage);
                if (c != 0) return c;
                c = b.Rarity.CompareTo(a.Rarity);
                return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
            }

            case ItemSortMode.DefenseDesc:
            {
                int c = b.Defense.CompareTo(a.Defense);
                if (c != 0) return c;
                c = b.Rarity.CompareTo(a.Rarity);
                return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
            }

            case ItemSortMode.NameAsc:
            {
                int c = string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
            }

            default:
                return a.ItemId.CompareTo(b.ItemId);
        }
    }

    private static int GetCraftablePriorityTier(IndexedItemEntry e)
    {
        if ((e.Categories & (ItemCategoryFlags.Weapon | ItemCategoryFlags.Armor | ItemCategoryFlags.Accessory)) != 0)
            return 3;
        if ((e.Categories & ItemCategoryFlags.PotionOrFood) != 0)
            return 2;
        if (!e.IsWallOrBasicDecor && e.Rarity > 0)
            return 1;
        return 0;
    }

    public static string SwapKeyboardLayout(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        Span<char> buffer = input.Length <= 128 ? stackalloc char[input.Length] : new char[input.Length];
        for (int i = 0; i < input.Length; i++)
        {
            char c = char.ToLowerInvariant(input[i]);
            if (_enToRu.TryGetValue(c, out char ru))
                buffer[i] = ru;
            else if (_ruToEn.TryGetValue(c, out char en))
                buffer[i] = en;
            else
                buffer[i] = c;
        }
        return new string(buffer);
    }

    private static void ParseQueryTokens(string rawQuery)
    {
        _nameTokens.Clear();
        _modFilters.Clear();
        _tooltipFilters.Clear();
        _stationFilters.Clear();

        if (string.IsNullOrWhiteSpace(rawQuery))
            return;

        ReadOnlySpan<char> span = rawQuery.AsSpan().Trim();
        int idx = 0;
        while (idx < span.Length)
        {
            while (idx < span.Length && char.IsWhiteSpace(span[idx]))
                idx++;

            if (idx >= span.Length)
                break;

            int start = idx;
            while (idx < span.Length && !char.IsWhiteSpace(span[idx]))
                idx++;

            ReadOnlySpan<char> tokenSpan = span.Slice(start, idx - start);
            if (tokenSpan.Length == 0)
                continue;

            char prefix = tokenSpan[0];
            if ((prefix == '@' || prefix == '#' || prefix == '$') && tokenSpan.Length > 1)
            {
                string body = tokenSpan[1..].ToString().ToLowerInvariant();
                switch (prefix)
                {
                    case '@':
                        _modFilters.Add(body);
                        break;
                    case '#':
                        _tooltipFilters.Add(body);
                        break;
                    case '$':
                        _stationFilters.Add(body);
                        break;
                }
            }
            else if (prefix != '@' && prefix != '#' && prefix != '$')
            {
                _nameTokens.Add(tokenSpan.ToString().ToLowerInvariant());
            }
        }
    }

    private static string JoinNameTokens(List<string> tokens)
    {
        if (tokens.Count == 0)
            return string.Empty;
        if (tokens.Count == 1)
            return tokens[0];
        return string.Join(' ', tokens);
    }

    private static bool MatchesModPrefixes(IndexedItemEntry item)
    {
        if (_modFilters.Count == 0)
            return true;

        for (int i = 0; i < _modFilters.Count; i++)
        {
            string modToken = _modFilters[i];
            bool matchKey = item.ModNameLower.Contains(modToken, StringComparison.Ordinal);
            bool matchDisplay = item.ModDisplayName.Contains(modToken, StringComparison.OrdinalIgnoreCase);
            bool matchTerrariaAlias = modToken is "terraria" or "van" && item.ModNameLower == "vanilla";
            if (!matchKey && !matchDisplay && !matchTerrariaAlias)
                return false;
        }
        return true;
    }

    private static bool MatchesTooltipPrefixes(IndexedItemEntry item)
    {
        if (_tooltipFilters.Count == 0)
            return true;

        string tip = item.TooltipLower ?? string.Empty;
        if (tip.Length == 0)
            return false;

        for (int i = 0; i < _tooltipFilters.Count; i++)
        {
            string q = _tooltipFilters[i];
            if (!tip.Contains(q, StringComparison.Ordinal))
            {
                string swapped = SwapKeyboardLayout(q);
                if (swapped.Length == 0 || !tip.Contains(swapped, StringComparison.Ordinal))
                    return false;
            }
        }
        return true;
    }

    private static bool MatchesStationPrefixes(IndexedItemEntry item)
    {
        if (_stationFilters.Count == 0)
            return true;

        string stations = item.StationTagsLower;
        if (string.IsNullOrEmpty(stations))
            return false;

        for (int i = 0; i < _stationFilters.Count; i++)
        {
            string q = _stationFilters[i];
            if (!stations.Contains(q, StringComparison.Ordinal))
            {
                string swapped = SwapKeyboardLayout(q);
                if (swapped.Length == 0 || !stations.Contains(swapped, StringComparison.Ordinal))
                    return false;
            }
        }
        return true;
    }

    private static int ScoreItemAgainstQuery(IndexedItemEntry item, string query, bool allowFuzzy)
    {
        int displayScore = ScoreText(item.DisplayNameLower, query, allowFuzzy);
        int internalScore = ScoreText(item.InternalNameLower, query, allowFuzzy);
        if (internalScore > 0)
            internalScore -= 5;

        return Math.Max(displayScore, internalScore);
    }

    public static int ScoreText(string target, string query, bool allowFuzzy)
    {
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(query))
            return 0;

        if (string.Equals(target, query, StringComparison.Ordinal))
            return 1200;

        if (target.StartsWith(query, StringComparison.Ordinal))
            return 900 - Math.Min(target.Length - query.Length, 80);

        int subIdx = target.IndexOf(query, StringComparison.Ordinal);
        if (subIdx >= 0)
        {
            bool atWordBoundary = subIdx == 0 || !char.IsLetterOrDigit(target[subIdx - 1]);
            int baseScore = atWordBoundary ? 720 : 520;
            return baseScore - Math.Min(subIdx * 3, 120) - Math.Min(target.Length - query.Length, 60);
        }

        if (!allowFuzzy)
            return 0;

        if (query.Length >= 2 && MatchesWordInitials(target, query))
        {
            return 640 - Math.Min(target.Length, 60);
        }

        int subseqScore = ScoreSubsequence(target, query);
        if (subseqScore > 0)
            return subseqScore;

        if (query.Length >= 4 && query.IndexOf(' ') < 0 && HasOneEditWordMatch(target, query))
        {
            return 260;
        }

        if (query.IndexOf(' ') > 0 && MatchesAllWordsUnordered(target, query))
        {
            return 480;
        }

        return 0;
    }

    private static bool MatchesAllWordsUnordered(string target, string query)
    {
        ReadOnlySpan<char> qSpan = query.AsSpan();
        int idx = 0;
        while (idx < qSpan.Length)
        {
            while (idx < qSpan.Length && qSpan[idx] == ' ')
                idx++;
            int start = idx;
            while (idx < qSpan.Length && qSpan[idx] != ' ')
                idx++;

            if (idx > start)
            {
                ReadOnlySpan<char> token = qSpan.Slice(start, idx - start);
                if (target.AsSpan().IndexOf(token, StringComparison.Ordinal) < 0)
                    return false;
            }
        }
        return true;
    }

    private static bool MatchesWordInitials(string target, string query)
    {
        if (target.IndexOf(query[0]) < 0)
            return false;

        int qIdx = 0;
        bool newWord = true;
        for (int i = 0; i < target.Length && qIdx < query.Length; i++)
        {
            char c = target[i];
            if (!char.IsLetterOrDigit(c))
            {
                newWord = true;
                continue;
            }

            if (newWord)
            {
                if (c == query[qIdx])
                    qIdx++;
                newWord = false;
            }
        }
        return qIdx == query.Length;
    }

    private static int ScoreSubsequence(string target, string query)
    {
        if (query.Length > target.Length)
            return 0;

        char firstQueryChar = query[0];
        int startSearchIdx = target.IndexOf(firstQueryChar);
        if (startSearchIdx < 0)
            return 0;

        char lastQueryChar = query[^1];
        if (lastQueryChar != ' ' && target.AsSpan(startSearchIdx).IndexOf(lastQueryChar) < 0)
            return 0;

        int qIdx = 0;
        int firstMatch = -1;
        int prevMatch = -1;
        int consecutive = 0;
        int wordStartBonuses = 0;
        int gapPenalty = 0;

        for (int i = startSearchIdx; i < target.Length && qIdx < query.Length; i++)
        {
            char qc = query[qIdx];
            if (qc == ' ')
            {
                qIdx++;
                i--;
                continue;
            }

            if (target[i] == qc)
            {
                if (firstMatch < 0)
                    firstMatch = i;

                if (prevMatch >= 0)
                {
                    int gap = i - prevMatch - 1;
                    if (gap == 0)
                        consecutive++;
                    else
                        gapPenalty += Math.Min(gap, 6) * 6;
                }

                if (i == 0 || !char.IsLetterOrDigit(target[i - 1]))
                    wordStartBonuses++;

                prevMatch = i;
                qIdx++;
            }
        }

        while (qIdx < query.Length && query[qIdx] == ' ')
            qIdx++;

        if (qIdx < query.Length)
            return 0;

        int span = prevMatch - firstMatch + 1;
        if (query.Length <= 2 && span > 10)
            return 0;
        if (span > query.Length * 5 + 6)
            return 0;

        int score = 320 + consecutive * 28 + wordStartBonuses * 35 - gapPenalty - Math.Min(firstMatch * 4, 60);
        return score >= 140 ? score : 0;
    }

    private static bool HasOneEditWordMatch(string target, string query)
    {
        // Exact 1-edit invariant: any 1-edit match MUST share at least one of the first 2 chars and one of the last 2 chars!
        // Vectorized IndexOf eliminates >98% of non-matching strings (especially cross-script ASCII vs Cyrillic) in nanoseconds.
        if (target.IndexOf(query[0]) < 0 && target.IndexOf(query[1]) < 0)
            return false;
        if (target.IndexOf(query[^1]) < 0 && target.IndexOf(query[^2]) < 0)
            return false;

        ReadOnlySpan<char> tSpan = target.AsSpan();
        ReadOnlySpan<char> qSpan = query.AsSpan();

        if (Math.Abs(tSpan.Length - qSpan.Length) <= 2 && IsWithinOneEdit(tSpan, qSpan))
            return true;

        int idx = 0;
        while (idx < tSpan.Length)
        {
            while (idx < tSpan.Length && !char.IsLetterOrDigit(tSpan[idx]))
                idx++;
            int start = idx;
            while (idx < tSpan.Length && char.IsLetterOrDigit(tSpan[idx]))
                idx++;

            if (idx > start)
            {
                ReadOnlySpan<char> word = tSpan.Slice(start, idx - start);
                if (word.Length >= 3)
                {
                    ReadOnlySpan<char> cmpWord = word.Length > qSpan.Length + 1
                        ? word[..Math.Min(word.Length, qSpan.Length)]
                        : word;
                    if (Math.Abs(cmpWord.Length - qSpan.Length) <= 1 &&
                        (cmpWord[0] == qSpan[0] || (cmpWord.Length > 1 && cmpWord[1] == qSpan[0]) || cmpWord[0] == qSpan[1]) &&
                        IsWithinOneEdit(cmpWord, qSpan))
                        return true;
                }
            }
        }

        return false;
    }

    private static bool IsWithinOneEdit(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int lenA = a.Length;
        int lenB = b.Length;
        if (Math.Abs(lenA - lenB) > 1)
            return false;

        int i = 0, j = 0, edits = 0;
        while (i < lenA && j < lenB)
        {
            if (a[i] == b[j])
            {
                i++;
                j++;
                continue;
            }

            if (edits == 0 && i + 1 < lenA && j + 1 < lenB && a[i] == b[j + 1] && a[i + 1] == b[j])
            {
                edits++;
                i += 2;
                j += 2;
                continue;
            }

            edits++;
            if (edits > 1)
                return false;

            if (lenA > lenB)
                i++;
            else if (lenB > lenA)
                j++;
            else
            {
                i++;
                j++;
            }
        }

        if (i < lenA || j < lenB)
            edits++;

        return edits <= 1;
    }
}
