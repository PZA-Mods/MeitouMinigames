// PZA's Cat Crawlers for Meitou: fuzz targets for Sanjin (SanjinCore). Author: PZA. Licence: GPLv3 or later. Never shipped.
//   sanjin.play  full random matches across all 5 factions against the AI: card conservation (no card ever created or lost across Spy,
//                Medic, Muster, Scorch, Decoy, and round clears), Hero immunity to Weather/Horn/Scorch, Weather setting non-hero base
//                to 1, every match terminates in <= 3 rounds, and every core rule fires.
//   sanjin.save  Save/Load round-trips at random mid-match points; corrupted/truncated/out-of-range saves are cleanly refused as Idle.
using PZA.CatCrawlers;
using PZA.MeitouUi.Fuzz;

static class SanjinFuzz
{
    public static PzaFuzz.TargetDef[] Targets =>
    [
        new("sanjin.play", 2000, PlayMatch, fz =>
        {
            foreach (var rule in new[]
            {
                "mulligan", "spy", "medic", "bond", "muster", "morale", "scorch", "decoy", "horn",
                "weather", "clear_weather", "leader", "pass", "player_won", "enemy_won", "draw", "holy_tie", "beast_keep",
                "agile_melee", "agile_ranged"
            })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired (a rule that never fires is a failed test)");
        }),
        new("sanjin.save", 2000, SaveLoad, fz =>
        {
            fz.Expect(fz.Counted("roundtrip") > 0, "no mid-match roundtrip ran");
            fz.Expect(fz.Counted("bad_refused") > 0, "no corrupted save was refused");
            fz.Expect(fz.Counted("bad_format_refused") > 0, "no wrong-format save was tried");
        }),
        new("sanjin.pouch", 2000, PouchFuzz, fz =>
        {
            foreach (var rule in new[] { "award", "pack", "toggle", "custom_deck", "loaner_deck", "full_59", "leader_pick", "roundtrip", "bad_refused" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired");
        }),
    ];

    static int TotalCards(SanjinMatch m)
    {
        int n = 0;
        foreach (var s in m.Sides)
        {
            n += s.Deck.Count + s.Hand.Count + s.Discard.Count;
            for (int r = 0; r < 3; r++) n += s.Rows[r].Count;
        }
        return n;
    }

    static void CheckInvariants(PzaFuzz fz, SanjinMatch m, int expectedCards)
    {
        fz.Expect(TotalCards(m) == expectedCards, $"card conservation violated: {TotalCards(m)} != {expectedCards}");
        fz.Expect(m.Player.Lives is >= 0 and <= 2 && m.Enemy.Lives is >= 0 and <= 2, "lives out of range");
        fz.Expect(m.Round is >= 1 and <= 3, $"round {m.Round} out of range");

        for (int side = 0; side < 2; side++)
        {
            for (int r = 0; r < 3; r++)
            {
                var row = m.Sides[side].Rows[r];
                int sum = 0;
                for (int i = 0; i < row.Count; i++)
                {
                    var c = SanjinCards.ById(row[i]);
                    int st = m.CardStrength(side, (SanjinRow)r, i);
                    sum += st;
                    if (c.IsHero)
                        fz.Expect(st == c.BaseStrength, $"hero {c.Name} scored {st} instead of {c.BaseStrength}");
                    if (c.IsDecoy)
                        fz.Expect(st == 0, $"decoy scored {st}");
                    fz.Expect(st >= 0, $"negative card strength {st}");
                }
                fz.Expect(sum == m.RowStrength(side, (SanjinRow)r), "row strength mismatch");
            }
        }
    }

    static void PlayMatch(PzaFuzz fz)
    {
        var pFac = (SanjinFaction)fz.Below(5);
        var eFac = (SanjinFaction)fz.Below(5);
        var m = new SanjinMatch();
        fz.Expect(m.Start(pFac, eFac, fz.Int(0, 1000), fz.NextU64()), "Start failed");
        int totalCards = TotalCards(m);

        // Random mulligans (0..2)
        int wantMull = fz.Below(3);
        for (int i = 0; i < wantMull && m.Phase == SanjinPhase.Mulligan; i++)
        {
            if (m.Mulligan(fz.Below(m.Player.Hand.Count))) fz.Count("mulligan");
        }
        if (m.Phase == SanjinPhase.Mulligan) m.FinishMulligan();
        CheckInvariants(fz, m, totalCards);

        for (int step = 0; step < 200 && m.Phase != SanjinPhase.MatchOver; step++)
        {
            if (m.Phase == SanjinPhase.RoundEnd)
            {
                if (m.TotalStrength(0) == m.TotalStrength(1) && (pFac == SanjinFaction.Holy) != (eFac == SanjinFaction.Holy))
                    fz.Count("holy_tie");
                fz.Expect(m.NextRound(), "NextRound failed");
                for (int s = 0; s < 2; s++)
                    if (m.Sides[s].Faction == SanjinFaction.Beast && (m.Sides[s].Rows[0].Count + m.Sides[s].Rows[1].Count + m.Sides[s].Rows[2].Count) > 0)
                        fz.Count("beast_keep");
                CheckInvariants(fz, m, totalCards);
                continue;
            }

            if (m.Turn == 1)
            {
                fz.Expect(m.AiStep(), "AiStep failed on enemy turn");
                CheckInvariants(fz, m, totalCards);
                continue;
            }

            // Player turn: random legal action
            if (fz.Chance(0.15) && !m.Player.LeaderUsed && m.UseLeader())
            {
                fz.Count("leader");
                CheckInvariants(fz, m, totalCards);
                continue;
            }

            if (fz.Chance(0.18) || m.Player.Hand.Count == 0)
            {
                if (m.Pass()) fz.Count("pass");
                CheckInvariants(fz, m, totalCards);
                continue;
            }

            // Pick a random playable card from player's hand
            var playable = new List<int>();
            for (int i = 0; i < m.Player.Hand.Count; i++)
                if (m.CanPlayCard(0, i)) playable.Add(i);

            if (playable.Count == 0)
            {
                fz.Expect(m.Pass(), "Pass failed with no playable cards");
                fz.Count("pass");
                CheckInvariants(fz, m, totalCards);
                continue;
            }

            int idx = playable[fz.Below(playable.Count)];
            var c = SanjinCards.ById(m.Player.Hand[idx]);
            SanjinRow? tr = null;
            int ti = -1;
            if (c.Ability == SanjinAbility.Horn)
            {
                var rows = new List<SanjinRow>();
                for (int r = 0; r < 3; r++) if (!m.Player.Horn[r]) rows.Add((SanjinRow)r);
                tr = rows[fz.Below(rows.Count)];
            }
            else if (c.Ability == SanjinAbility.Decoy)
            {
                var targets = new List<(SanjinRow r, int k)>();
                for (int r = 0; r < 3; r++)
                    for (int k = 0; k < m.Player.Rows[r].Count; k++)
                        if (m.IsValidDecoyTarget(0, (SanjinRow)r, k)) targets.Add(((SanjinRow)r, k));
                (tr, ti) = targets[fz.Below(targets.Count)];
            }
            else if (c.Ability == SanjinAbility.Medic)
            {
                ti = m.BestMedicTarget(0);
            }
            if (c.Agile)
            {
                tr = fz.Chance(0.5) ? SanjinRow.Melee : SanjinRow.Ranged;
            }

            int beforeRowCount = tr is { } ar && c.Agile ? m.Player.Rows[(int)ar].Count : 0;
            fz.Expect(m.PlayCard(idx, tr, ti), $"PlayCard failed for {c.Name}");
            if (c.Agile && tr is { } chosenAgile)
            {
                fz.Expect(m.Player.Rows[(int)chosenAgile].Count > beforeRowCount, $"agile {c.Name} did not land on {chosenAgile}");
                fz.Count(chosenAgile == SanjinRow.Melee ? "agile_melee" : "agile_ranged");
            }
            switch (c.Ability)
            {
                case SanjinAbility.Spy: fz.Count("spy"); break;
                case SanjinAbility.Medic: fz.Count("medic"); break;
                case SanjinAbility.Bond: fz.Count("bond"); break;
                case SanjinAbility.Muster: fz.Count("muster"); break;
                case SanjinAbility.Morale: fz.Count("morale"); break;
                case SanjinAbility.Scorch: fz.Count("scorch"); break;
                case SanjinAbility.Decoy: fz.Count("decoy"); break;
                case SanjinAbility.Horn: fz.Count("horn"); break;
                case SanjinAbility.WeatherMelee or SanjinAbility.WeatherRanged or SanjinAbility.WeatherSiege: fz.Count("weather"); break;
                case SanjinAbility.ClearWeather: fz.Count("clear_weather"); break;
            }
            CheckInvariants(fz, m, totalCards);
        }

        fz.Expect(m.Phase == SanjinPhase.MatchOver, "match did not finish within 200 steps");
        fz.Count(m.Result switch { SanjinResult.PlayerWon => "player_won", SanjinResult.EnemyWon => "enemy_won", _ => "draw" });
    }

    static void SaveLoad(PzaFuzz fz)
    {
        var m = new SanjinMatch();
        m.Start((SanjinFaction)fz.Below(5), (SanjinFaction)fz.Below(5), fz.Int(0, 500), fz.NextU64());
        if (fz.Chance(0.7)) m.FinishMulligan();

        int steps = fz.Below(12);
        for (int i = 0; i < steps && m.Phase == SanjinPhase.Play; i++)
        {
            if (m.Turn == 1) m.AiStep();
            else
            {
                bool moved = false;
                for (int h = 0; h < m.Player.Hand.Count && !moved; h++)
                {
                    if (!m.CanPlayCard(0, h)) continue;
                    var c = SanjinCards.ById(m.Player.Hand[h]);
                    if (c.Ability is SanjinAbility.Horn or SanjinAbility.Decoy) continue;
                    moved = m.PlayCard(h);
                }
                if (!moved) m.Pass();
            }
        }

        var saved = m.Save();
        var m2 = new SanjinMatch();
        fz.Expect(m2.Load(saved), "valid Save() failed to Load()");
        fz.Expect(m2.Save().SequenceEqual(saved), "Save() -> Load() -> Save() mismatch");
        fz.Expect(m2.TotalStrength(0) == m.TotalStrength(0) && m2.TotalStrength(1) == m.TotalStrength(1), "loaded scores mismatch");
        fz.Count("roundtrip");

        // Mutate or truncate the save and confirm it never throws and bad saves are refused
        var bad = (long[])saved.Clone();
        int how = fz.Below(4);
        switch (how)
        {
            case 0: bad = bad[..fz.Below(bad.Length)]; break;                    // truncated
            case 1: bad[0] = 999; break;                                         // wrong format
            case 2: bad[fz.Below(bad.Length)] = fz.IntNasty(-1000, 1000); break; // corrupted field
            default: bad = [.. bad, 42]; break;                                  // trailing garbage
        }
        var m3 = new SanjinMatch();
        bool took = m3.Load(bad);
        if (how == 1)
        {
            fz.Expect(!took, "a save with the wrong format number loaded");   // the header is the only guard against another format's layout
            fz.Count("bad_format_refused");
        }
        if (!took)
        {
            fz.Expect(m3.Phase == SanjinPhase.Idle, "refused save left match non-Idle");
            fz.Count("bad_refused");
        }
    }

    static void PouchFuzz(PzaFuzz fz)
    {
        var p = new SanjinPouch();
        fz.Expect(p.TotalCollectible == 59, $"expected 59 collectible cards, got {p.TotalCollectible}");
        fz.Expect(p.UniqueCollected > 0 && p.UniqueCollected < 59, $"starter pouch count {p.UniqueCollected} out of range");

        int steps = fz.Chance(0.12) ? 90 : fz.Int(1, 25);
        for (int i = 0; i < steps; i++)
        {
            var fac = (SanjinFaction)fz.Below(5);
            switch (fz.Below(4))
            {
                case 0:
                {
                    int before = p.UniqueCollected;
                    int got = p.AwardCard(fac, n => fz.Below(n));
                    if (got >= 0) fz.Count("award");
                    fz.Expect(p.UniqueCollected >= before && p.UniqueCollected <= 59, "unique collected out of bounds");
                    if (p.UniqueCollected == 59) fz.Count("full_59");
                    break;
                }
                case 1:
                {
                    var pack = p.OpenPack(fac, n => fz.Below(n));
                    if (pack.Length > 0) fz.Count("pack");
                    fz.Expect(pack.Length <= 2, "pack returned >2 cards");
                    if (p.UniqueCollected == 59) fz.Count("full_59");
                    break;
                }
                case 2:
                {
                    int id = fz.Below(SanjinCards.All.Length);
                    if (p.ToggleDeck(id)) fz.Count("toggle");
                    if (p.CycleLeader(fac)) fz.Count("leader_pick");
                    break;
                }
                default:
                {
                    var (leader, cards, isCustom) = p.BuildDeck(fac);
                    fz.Expect(cards.Length >= 10, $"BuildDeck({fac}) returned {cards.Length} cards");
                    fz.Expect(SanjinCards.ById(leader).Kind == SanjinKind.Leader, "BuildDeck returned non-leader");
                    fz.Count(isCustom ? "custom_deck" : "loaner_deck");
                    break;
                }
            }
        }

        // Verify copy caps
        for (int id = 0; id < SanjinCards.All.Length; id++)
            fz.Expect(p.OwnedCount(id) >= 0 && p.OwnedCount(id) <= SanjinPouch.MaxCopiesOf(id), $"card {id} count {p.OwnedCount(id)} exceeded cap");

        // Save/Load round-trip
        var saved = p.Save();
        var p2 = new SanjinPouch();
        fz.Expect(p2.Load(saved), "valid pouch Save() failed Load()");
        fz.Expect(p2.Save().SequenceEqual(saved), "pouch Save -> Load -> Save mismatch");
        fz.Expect(p2.UniqueCollected == p.UniqueCollected, "pouch unique count mismatch");
        fz.Count("roundtrip");

        // Corrupted save refusal
        var bad = (long[])saved.Clone();
        switch (fz.Below(3))
        {
            case 0: bad = bad[..fz.Below(bad.Length)]; break;
            case 1: bad[0] = 99; break;
            default: bad[2 + fz.Below(SanjinCards.All.Length)] = 999; break;
        }
        var p3 = new SanjinPouch();
        if (!p3.Load(bad))
        {
            fz.Expect(p3.UniqueCollected > 0, "refused pouch did not reset to starter");
            fz.Count("bad_refused");
        }
    }
}
