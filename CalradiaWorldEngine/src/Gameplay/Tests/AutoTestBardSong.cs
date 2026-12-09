using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>The proof word of the 0.1.1 bard hotfix (HOTFIX_0_1_1.md row 10), test code only: the same file on both arms.</summary>
    public partial class AutoTestPlay
    {
        /// <summary>"play:bardsong", launched after play:townfight (its witnessed blow records a Crime deed, Law.cs:203): the start
        /// town's tavern bard asked "Sing of my deeds" in a real talk while the newest deed is not a fight's. In 0.1 the song's line
        /// throws (Verses has the four fight kinds only); with the hotfix he sings. In by the tavern door's own prompt (the start
        /// town's room stands in its building with interiors_in_buildings=1, MiniHy's settings); a musician spoken to through the
        /// use key. Asserts: the newest deed is not a fight's; inside; the line offered and taken; a song on the screen; no
        /// exception (an exception fails the word through AutoTestPlay's own catch, with its stack).</summary>
        private IEnumerable<float> BardSong()
        {
            InteractionHub hub = InteractionHub.Instance;
            TavernExtras tx = TavernExtras.Instance;
            if (hub == null || tx == null) { Fail("a system is missing"); yield break; }
            Settlement town = StartTown();
            Companions.Deed deed = Companions.Deeds.All.Where(d => d.When.ElapsedDaysUntilNow <= 14f).LastOrDefault();
            Record($"  the newest deed the bard would sing: {deed?.Kind.ToString() ?? "none"} ({deed?.Who}); alive_tavern_bard {(BattleSettings.AliveTavernBard ? 1 : 0)}");
            if (deed == null || deed.Kind <= Companions.DeedKind.Execution)
            {
                // (a word that rides an omnibus brings its own state: a Job deed, as every finished quest records, is what the bard then sings)
                Companions.Deeds.Add(new Companions.Deed { Kind = Companions.DeedKind.Job, When = CampaignTime.Now, Who = "the test" });
                deed = Companions.Deeds.All.LastOrDefault();
                Record("  (a Job deed made for the bard to sing: none newer that is not a fight's)");
            }
            Check(deed != null && deed.Kind > Companions.DeedKind.Execution, $"the newest deed is not a fight's ({deed?.Kind.ToString() ?? "none"})");
            var door = Interiors.Interiors.DoorFrame(town.StringId, "tavern");
            if (!door.HasValue) { Fail($"{town.Name} has no tavern door"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 19f;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
            yield return 3f;
            Vec2 o = door.Value.Outward.LengthSquared > 1e-4f ? door.Value.Outward.Normalized() : new Vec2(0f, 1f);
            Vec3 d = door.Value.Door;
            Vec2 stand = d.AsVec2 + o * 1.6f;
            _world.MainAgent.TeleportToPosition(new Vec3(stand.x, stand.y, d.z + 0.2f));
            _world.MainAgent.LookDirection = new Vec3(-o.x, -o.y, 0f);
            for (int i = 0; i < 30 && presence != null && presence.Inside != town; i++) yield return 1f;
            for (int i = 0; i < 120 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;

            // In by the door's own prompt.
            UsableMissionObject use = null;
            for (int i = 0; i < 40 && use == null; i++)
            {
                float best = 3f;
                foreach (GameEntity e in _world.Scene.FindEntitiesWithTag("Pilot"))
                {
                    float dist = (e.GlobalPosition - d).Length;
                    UsableMissionObject u = dist < best ? e.GetFirstScriptOfType<UsableMissionObject>() : null;
                    if (u != null) { best = dist; use = u; }
                }
                if (use == null) yield return 0.5f;
            }
            string doorPrompt = use != null ? hub.Prompt(use) : null;
            Record($"  the tavern door: \"{doorPrompt}\"");
            if (doorPrompt != null) hub.TryInteract(use);
            for (int i = 0; i < 120 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern"); i++) yield return 0.5f;
            bool inside = Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern";
            Check(inside, $"in {town.Name}'s tavern by its door ({Interiors.Interiors.Current?.LocationId ?? "outside"})");
            if (!inside) { CampaignTicker.ForcedHour = -1f; yield break; }
            yield return 3f;

            // The player's own way, both arms (R-70: alive_tavern_fixes; the coordinator, 11-15: the proof is unforced -- walk to the musician, Talk, the song line).
            // Arm A, as shipped (alive_tavern_fixes=0): the room's musicians on its music points are the tavern's own and offer no Talk (runs 20261113_010025, 20261114_223703 and _003447).
            Pin("alive_tavern_fixes", "0");
            Agent bard = null;
            int tried = 0, withPrompt = 0;
            var musicians = new List<Agent>();
            for (int pass = 0; pass < 20 && musicians.Count == 0; pass++)
            {
                Agent me0 = _world.MainAgent;
                musicians = _world.Agents.Where(a => a.IsActive() && a.IsHuman && (a.Character as CharacterObject)?.Occupation == Occupation.Musician && (a.Position - me0.Position).Length < 60f)
                    .OrderBy(a => (a.Position - me0.Position).LengthSquared).Take(8).ToList();
                if (musicians.Count == 0) yield return 1f;
            }
            Check(musicians.Count > 0, $"musicians in the room ({musicians.Count})");
            if (musicians.Count == 0) { Interiors.Interiors.Exit(); CampaignTicker.ForcedHour = -1f; yield break; }
            foreach (Agent m in musicians)
            {
                tried++;
                Agent me0 = _world.MainAgent;
                Vec2 away = (me0.Position.AsVec2 - m.Position.AsVec2).LengthSquared > 0.01f ? (me0.Position.AsVec2 - m.Position.AsVec2).Normalized() : new Vec2(1f, 0f);
                Vec2 beside = m.Position.AsVec2 + away * 1.5f;
                me0.TeleportToPosition(new Vec3(beside.x, beside.y, m.Position.z + 0.05f));
                yield return 1.2f;
                string pr = hub.Prompt(m);
                Record($"  A (as shipped): musician {m.Name} ({m.Position.x:F0},{m.Position.y:F0}): use-key prompt {(pr == null ? "none" : "'" + pr + "'")}; ours {TavernLife.Instance?.IsOurMusician(m)}");
                if (pr != null) withPrompt++;
            }
            Check(withPrompt == 0 || musicians.Any(m => TavernLife.Instance?.IsOurMusician(m) != true), $"A: as shipped the tavern's own musicians offer no Talk ({withPrompt} of {tried} had a prompt): the defect");
            // Arm B: alive_tavern_fixes=1: a musician the use key can speak to.
            Pin("alive_tavern_fixes", "1");
            for (int pass = 0; pass < 6 && bard == null; pass++)
            {
                foreach (Agent m in musicians)
                {
                    Agent me0 = _world.MainAgent;
                    Vec2 away = (me0.Position.AsVec2 - m.Position.AsVec2).LengthSquared > 0.01f ? (me0.Position.AsVec2 - m.Position.AsVec2).Normalized() : new Vec2(1f, 0f);
                    Vec2 beside = m.Position.AsVec2 + away * 1.5f;
                    me0.TeleportToPosition(new Vec3(beside.x, beside.y, m.Position.z + 0.05f));
                    yield return 1.2f;
                    string pr = hub.Prompt(m);
                    Record($"  B (alive_tavern_fixes=1): musician {m.Name}: use-key prompt {(pr == null ? "none" : "'" + pr + "'")}");
                    if (pr != null) { bard = m; break; }
                }
                if (bard == null) yield return 1f;
            }
            Check(bard != null, $"B: a musician in the room the use key can speak to ({bard?.Name})");
            if (bard == null)
            {
                // The last resort (the release candidate's way, run 20261113_010517): the song line proven by its own conversation consequence, invoked as its click runs it.
                Record("  B: no musician offers Talk even with alive_tavern_fixes=1: the song line's own consequence is run instead (the unforced proof failed above)");
                foreach (float s in SongByItsConsequence(tx, deed)) yield return s;
                Interiors.Interiors.Exit();
                yield return 3f;
                CampaignTicker.ForcedHour = -1f;
                yield break;
            }
            Agent self = _world.MainAgent;
            Vec2 side = (self.Position.AsVec2 - bard.Position.AsVec2).LengthSquared > 0.01f ? (self.Position.AsVec2 - bard.Position.AsVec2).Normalized() : new Vec2(1f, 0f);
            Vec2 by = bard.Position.AsVec2 + side * 1.5f;
            self.TeleportToPosition(new Vec3(by.x, by.y, bard.Position.z + 0.05f));
            yield return 1.5f;
            string prompt = null;
            for (int i = 0; i < 20 && (prompt = hub.Prompt(bard)) == null; i++) yield return 0.5f;
            Check(prompt != null, $"the musician can be spoken to through the use key (\"{prompt}\")");
            if (prompt == null) { Interiors.Interiors.Exit(); CampaignTicker.ForcedHour = -1f; yield break; }

            // "Sing of my deeds."
            int songs = tx.Songs;
            bool took = false;
            var heard = new List<string>();
            foreach (float s in RealTalk(bard, opt => { if (took || opt.Id != "cwe_bard_sing") return false; took = true; return true; }, heard)) yield return s;
            foreach (string line in heard.Take(3)) Record($"  [bard] {line}");
            Check(took, "\"Sing of my deeds, bard.\" was offered and taken");
            yield return 22f;   // (four lines, 4.5 s apart, from 3 s after the line)
            Check(tx.Songs == songs + 1, $"the bard sang of the {deed?.Kind.ToString() ?? "?"} deed ({tx.Songs - songs} songs; {tx.LastSong})");
            Interiors.Interiors.Exit();
            yield return 3f;
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>The song line's conversation consequence invoked as its click runs it (found among the conversation manager's
        /// sentences by its id, cwe_bard_sing), with a deed that is not a fight's as the newest (one is made when there is none: a
        /// Job deed, as every finished quest records). On 0.1 it throws KeyNotFoundException (recorded as a FAIL with the exception);
        /// with the hotfix the guard and the fallback verse sing.</summary>
        private IEnumerable<float> SongByItsConsequence(TavernExtras tx, Companions.Deed deed)
        {
            if (deed == null || deed.Kind <= Companions.DeedKind.Execution)
            {
                Companions.Deeds.Add(new Companions.Deed { Kind = Companions.DeedKind.Job, When = CampaignTime.Now, Who = "the test" });
                Record("  (a Job deed made for the direct proof: none newer that is not a fight's)");
            }
            object cm = Campaign.Current.ConversationManager;
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            object sing = null;
            int seen = 0;
            foreach (System.Reflection.FieldInfo f in cm.GetType().GetFields(all))
            {
                if (f.FieldType == typeof(string) || !(f.GetValue(cm) is System.Collections.IEnumerable list)) continue;
                foreach (object x in list)
                {
                    if (x == null || x.GetType().Name != "ConversationSentence") continue;
                    seen++;
                    object id = x.GetType().GetProperty("Id", all)?.GetValue(x) ?? x.GetType().GetField("Id", all)?.GetValue(x);
                    if (id as string == "cwe_bard_sing") { sing = x; break; }
                }
                if (sing != null) break;
            }
            System.Delegate consequence = null;
            if (sing != null)
            {
                foreach (System.Reflection.FieldInfo f in sing.GetType().GetFields(all))
                {
                    if (!typeof(System.Delegate).IsAssignableFrom(f.FieldType) || f.Name.IndexOf("Consequence", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    consequence = f.GetValue(sing) as System.Delegate;
                    if (consequence != null) break;
                }
            }
            Record($"  the direct proof: cwe_bard_sing {(sing != null ? "found" : "MISSING")} among {seen} sentences; its consequence {(consequence != null ? consequence.Method.Name : "none")}");
            if (consequence == null) { Fail("the song line's consequence could not be found"); yield break; }
            int songs = tx.Songs;
            string thrown = null;
            try { consequence.DynamicInvoke(); }
            catch (System.Reflection.TargetInvocationException e)
            {
                System.Exception inner = e.InnerException ?? e;
                thrown = $"{inner.GetType().Name}: {inner.Message}";
                Record($"  the song's consequence threw {thrown}\n{inner.StackTrace}");
            }
            yield return 22f;   // (four lines, 4.5 s apart, from 3 s after the line)
            Check(thrown == null, $"the song's consequence ran without an exception ({thrown ?? "none"})");
            Check(tx.Songs == songs + 1, $"the bard sang ({tx.Songs - songs} songs; {tx.LastSong})");
        }
    }
}
