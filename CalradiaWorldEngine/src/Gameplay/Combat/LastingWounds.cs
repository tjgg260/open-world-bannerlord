using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>The lasting wounds a hero can carry (COMBAT.md section 7). Flags, saved as an int per hero.</summary>
    [Flags]
    public enum Wound
    {
        None = 0,
        LostLeftHand = 1,
        LostRightHand = 2,
        LostLeftEye = 4,
        LostRightEye = 8,
        CrippledLeg = 16,
        BrokenNose = 32,
        Scarred = 64,
        // COMBAT.md 7.5's designed rows (combat_lasting_wounds_more):
        LostLeftArm = 128,
        LostRightArm = 256,
        LostFingers = 512,
        LostLeftLeg = 1024,
        LostRightLeg = 2048,
        BadKnee = 4096,
        Concussion = 8192,
        LungWound = 16384,
        BadBack = 32768,
        ShoulderWound = 65536,
        BrokenRibs = 131072,      // not lasting: heals in about 30 days (sooner with a surgeon)
        // The rare rows (combat_lasting_wounds_rare); blindness is both eyes lost, not a flag of its own:
        Deaf = 262144,            // one ear, from a heavy blunt blow to the head
        Burned = 524288,          // burn scars, from fire (burning missiles, fire pots, burning ships)
    }

    /// <summary>
    /// Lasting wounds for heroes (switch combat_lasting_wounds): rolled from severe hits and from being knocked out in
    /// battle, mitigated by the party surgeon's Medicine within the hour, carried for good (saved), adapted to over time
    /// (the off hand learns), and eased by prosthetics a smith makes (a hook, a wooden leg).
    /// <list type="bullet">
    /// <item><b>Rolls</b> (in a mission, <see cref="RollFromBlow"/>): a hit of at least 25 % of a hero's health on the arm
    /// (a cut: the hand), the head (cut or pierce: the eye; blunt: the nose; a cut: a scar), the legs (crippled) or
    /// anywhere (a cut: a scar); being knocked out doubles the odds of the last blow's wound. Off-screen battles: native's
    /// HeroWounded, a small chance of one wound of any kind.</item>
    /// <item><b>Mitigation</b>: the hero's party surgeon (native EffectiveSurgeon) saves the limb or the eye with chance
    /// Medicine / 400 (at most 60 %); scars and noses are not saved.</item>
    /// <item><b>Effects</b>: a lost hand -- no two-handed weapons, bows or crossbows (the inventory refuses them,
    /// CharacterHelper.CanUseItem), one thing in the other hand (a shield or a weapon), slower swings until adapted; a
    /// lost eye -- worse aim, a darkened side for the player; a crippled leg -- slower; a broken nose or scars -- lords who
    /// value courage warm to him a little faster, the rest a little slower (DiplomacyModel.GetEffectiveRelationChange), a
    /// scar's renown once. The mission effects are CombatMechanics' (the stat postfix, the hands).</item>
    /// <item><b>Visuals</b>: scars and a lost eye are native face tattoos (skins.xml: scar_male_a..r, the blindrighteye /
    /// blindlefteye ones), set on the hero for good (Hero.ModifyHair); a lost hand scales the hand bone down
    /// (MBAgentVisuals.ApplySkeletonScale) in missions.</item>
    /// <item><b>Adaptation and prosthetics</b>: the off hand trains a little each day (One Handed speeds it); an iron hook
    /// (cwe_hook_hand) lets a one-handed hero strap a shield to the lost hand again; a wooden leg (cwe_wooden_leg) eases a
    /// crippled leg. A town's smith fits them ("Can you make me a hook / a wooden leg?").</item>
    /// </list>
    /// </summary>
    public sealed class LastingWounds : CampaignBehaviorBase
    {
        public static bool On => BattleSettings.CombatLastingWounds;
        /// <summary>COMBAT.md 7.5's designed wounds (arms, fingers, legs, knee, concussion, lung, back, shoulder, ribs).</summary>
        public static bool MoreOn => On && BattleSettings.CombatLastingWoundsMore;
        /// <summary>COMBAT.md 7.5's rare rows: blindness (both eyes), deafness, burns.</summary>
        public static bool RareOn => On && BattleSettings.CombatLastingWoundsRare;
        /// <summary>Both eyes lost.</summary>
        public static bool Blind(Hero h) => Has(h, Wound.LostLeftEye) && Has(h, Wound.LostRightEye);
        public const Wound LostHandOrArm = Wound.LostLeftHand | Wound.LostRightHand | Wound.LostLeftArm | Wound.LostRightArm;
        public const Wound LostArm = Wound.LostLeftArm | Wound.LostRightArm;
        public const Wound LostLeg = Wound.LostLeftLeg | Wound.LostRightLeg;
        public static LastingWounds Instance => Campaign.Current?.GetCampaignBehavior<LastingWounds>();

        /// <summary>Tests: multiplies every roll's chance (1 = as designed).</summary>
        public static float ChanceScale = 1f;
        /// <summary>Tests: the surgeon's save chance instead of Medicine / 400 (null = the skill).</summary>
        public static float? SurgeonOverride;

        private Dictionary<Hero, int> _wounds = new Dictionary<Hero, int>();
        private Dictionary<Hero, float> _adapted = new Dictionary<Hero, float>();
        private Dictionary<Hero, int> _scars = new Dictionary<Hero, int>();
        private Dictionary<Hero, float> _ribsHealAt = new Dictionary<Hero, float>();   // campaign day the ribs knit
        // A physician's cure for the player (COMBAT.md 7.3, combat_physician): the town, and the day it is done.
        private string _cureTown = "";
        private float _cureDoneAt = -1f, _cureAwaySince = -1f;
        public const int CurePrice = 800, CureDays = 14;
        private readonly List<(Hero Hero, Wound Wound, string Why)> _pending = new List<(Hero, Wound, string)>();

        public int Rolled, Saved, Applied;

        public const string HookId = "cwe_hook_hand", WoodenLegId = "cwe_wooden_leg";

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, ResolvePending);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Adapt);
            CampaignEvents.HeroWounded.AddNonSerializedListener(this, OnHeroWounded);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("cwe_lasting_wounds", ref _wounds);
            dataStore.SyncData("cwe_lasting_wounds_adapted", ref _adapted);
            dataStore.SyncData("cwe_lasting_wounds_scars", ref _scars);
            dataStore.SyncData("cwe_lasting_wounds_ribs", ref _ribsHealAt);
            _ribsHealAt = _ribsHealAt ?? new Dictionary<Hero, float>();
            dataStore.SyncData("cwe_lasting_wounds_cure_town", ref _cureTown);
            dataStore.SyncData("cwe_lasting_wounds_cure_done", ref _cureDoneAt);
            _cureTown = _cureTown ?? "";
            _wounds = _wounds ?? new Dictionary<Hero, int>();
            _adapted = _adapted ?? new Dictionary<Hero, float>();
            _scars = _scars ?? new Dictionary<Hero, int>();
        }

        // ---------------------------------------------------------------- queries

        public static Wound Of(Hero h)
        {
            LastingWounds w = Instance;
            return h == null || w == null || !w._wounds.TryGetValue(h, out int v) ? Wound.None : (Wound)v;
        }

        public static bool Has(Hero h, Wound w) => (Of(h) & w) != 0;
        public static bool OneHanded(Hero h) => Has(h, LostHandOrArm);
        public static float Adapted(Hero h) => h != null && Instance != null && Instance._adapted.TryGetValue(h, out float a) ? a : 0f;
        public static int Scars(Hero h) => h != null && Instance != null && Instance._scars.TryGetValue(h, out int n) ? n : 0;

        public static bool Wears(Hero h, string itemId)
        {
            Equipment[] sets = { h?.BattleEquipment, h?.CivilianEquipment };
            return sets.Any(e => e != null && Enumerable.Range(0, (int)EquipmentIndex.NumEquipmentSetSlots).Any(i => e[i].Item?.StringId == itemId));
        }

        public static string Describe(Hero h)
        {
            Wound w = Of(h);
            var parts = new List<string>();
            if ((w & Wound.LostLeftHand) != 0) parts.Add("lost his left hand");
            if ((w & Wound.LostRightHand) != 0) parts.Add("lost his right hand");
            if ((w & (Wound.LostLeftEye | Wound.LostRightEye)) == (Wound.LostLeftEye | Wound.LostRightEye)) parts.Add("blind");
            else if ((w & Wound.LostLeftEye) != 0) parts.Add("blind in the left eye");
            else if ((w & Wound.LostRightEye) != 0) parts.Add("blind in the right eye");
            if ((w & Wound.Deaf) != 0) parts.Add("deaf in one ear");
            if ((w & Wound.Burned) != 0) parts.Add("burn scars");
            if ((w & Wound.CrippledLeg) != 0) parts.Add("a crippled leg");
            if ((w & Wound.LostLeftArm) != 0) parts.Add("lost his left arm");
            if ((w & Wound.LostRightArm) != 0) parts.Add("lost his right arm");
            if ((w & Wound.LostFingers) != 0) parts.Add("lost fingers");
            if ((w & Wound.LostLeftLeg) != 0) parts.Add("lost his left leg below the knee");
            if ((w & Wound.LostRightLeg) != 0) parts.Add("lost his right leg below the knee");
            if ((w & Wound.BadKnee) != 0) parts.Add("a bad knee");
            if ((w & Wound.Concussion) != 0) parts.Add("a lasting concussion");
            if ((w & Wound.LungWound) != 0) parts.Add("a wounded lung");
            if ((w & Wound.BadBack) != 0) parts.Add("a bad back");
            if ((w & Wound.ShoulderWound) != 0) parts.Add("a bad shoulder");
            if ((w & Wound.BrokenRibs) != 0) parts.Add("broken ribs (healing)");
            if ((w & Wound.BrokenNose) != 0) parts.Add("a broken nose");
            int scars = Scars(h);
            if (scars > 0) parts.Add(scars == 1 ? "a scar" : $"{scars} scars");
            string s = string.Join(", ", parts);
            if (h != null && h.IsFemale) s = s.Replace(" his ", " her ");
            return s;
        }

        // ---------------------------------------------------------------- rolls

        /// <summary>A hero's agent took a heavy blow (CombatMechanics.OnAgentHit), or was knocked out by it.</summary>
        public void RollFromBlow(Hero h, BoneBodyPartType part, DamageTypes type, float share, bool knockedOut, bool fire = false)
        {
            if (!On || h == null || !h.IsAlive || (share < 0.25f && !knockedOut)) return;
            float scale = (knockedOut ? 2f : 1f) * Math.Max(1f, share / 0.25f) * ChanceScale;
            void Try(Wound w, float chance, string why)
            {
                if (MBRandom.RandomFloat < chance * scale) Queue(h, w, why);
            }
            Rolled++;
            switch (part)
            {
                case BoneBodyPartType.ArmLeft:
                case BoneBodyPartType.ShoulderLeft:
                    if (type == DamageTypes.Cut) Try(Wound.LostLeftHand, 0.03f, "a cut to the left arm");
                    break;
                case BoneBodyPartType.ArmRight:
                case BoneBodyPartType.ShoulderRight:
                    if (type == DamageTypes.Cut) Try(Wound.LostRightHand, 0.03f, "a cut to the right arm");
                    break;
                case BoneBodyPartType.Head:
                case BoneBodyPartType.Neck:
                    if (type == DamageTypes.Cut || type == DamageTypes.Pierce) Try(MBRandom.RandomFloat < 0.5f ? Wound.LostLeftEye : Wound.LostRightEye, 0.025f, "a blow to the face");
                    if (type == DamageTypes.Blunt) Try(Wound.BrokenNose, 0.06f, "a blow to the face");
                    break;
                case BoneBodyPartType.Legs:
                    Try(Wound.CrippledLeg, type == DamageTypes.Blunt ? 0.04f : 0.025f, "a blow to the leg");
                    break;
            }
            if (type == DamageTypes.Cut) Try(Wound.Scarred, part == BoneBodyPartType.Head ? 0.15f : 0.08f, "a deep cut");
            if (RareOn)
            {
                if (part == BoneBodyPartType.Head && type == DamageTypes.Blunt && (share >= 0.5f || knockedOut)) Try(Wound.Deaf, 0.03f, "a blow to the head");
                if (fire) Try(Wound.Burned, 0.12f, "fire");
            }
            if (!MoreOn) return;
            bool heavy = share >= 0.5f || knockedOut;
            switch (part)
            {
                case BoneBodyPartType.ArmLeft:
                    if (type == DamageTypes.Cut && heavy) Try(Wound.LostLeftArm, 0.01f, "a cut through the left arm");
                    if (type == DamageTypes.Cut) Try(Wound.LostFingers, 0.02f, "a cut to the hand");
                    break;
                case BoneBodyPartType.ArmRight:
                    if (type == DamageTypes.Cut && heavy) Try(Wound.LostRightArm, 0.01f, "a cut through the right arm");
                    if (type == DamageTypes.Cut) Try(Wound.LostFingers, 0.02f, "a cut to the hand");
                    break;
                case BoneBodyPartType.ShoulderLeft:
                case BoneBodyPartType.ShoulderRight:
                    if (type != DamageTypes.Cut) Try(Wound.ShoulderWound, 0.03f, "a blow to the shoulder");
                    break;
                case BoneBodyPartType.Head:
                    if (type == DamageTypes.Blunt) Try(Wound.Concussion, 0.03f, "a blow to the head");
                    break;
                case BoneBodyPartType.Chest:
                    if (type == DamageTypes.Pierce) Try(Wound.LungWound, 0.025f, "a thrust to the chest");
                    if (type == DamageTypes.Blunt) Try(Wound.BrokenRibs, 0.06f, "a blow to the ribs");
                    break;
                case BoneBodyPartType.Abdomen:
                    if (type == DamageTypes.Blunt) { Try(Wound.BadBack, 0.02f, "a blow to the back"); Try(Wound.BrokenRibs, 0.04f, "a blow to the ribs"); }
                    break;
                case BoneBodyPartType.Legs:
                    if (type == DamageTypes.Blunt) Try(Wound.BadKnee, 0.03f, "a blow to the knee");
                    if (type == DamageTypes.Cut && heavy) Try(MBRandom.RandomFloat < 0.5f ? Wound.LostLeftLeg : Wound.LostRightLeg, 0.01f, "a cut through the leg");
                    break;
            }
        }

        /// <summary>Off-screen battles (and every wound native counts): a small chance of one lasting wound.</summary>
        private void OnHeroWounded(Hero h)
        {
            if (!On || h == null || Mission.Current != null && CombatMechanics.Instance != null) return;   // fought here: the blows decide
            if (MBRandom.RandomFloat >= 0.03f * ChanceScale) return;
            Wound[] any = MoreOn
                ? new[] { Wound.LostLeftHand, Wound.LostRightHand, Wound.LostLeftEye, Wound.LostRightEye, Wound.CrippledLeg, Wound.BrokenNose, Wound.Scarred, Wound.Scarred, Wound.Scarred,
                          Wound.LostFingers, Wound.BadKnee, Wound.Concussion, Wound.LungWound, Wound.BadBack, Wound.ShoulderWound, Wound.BrokenRibs, Wound.BrokenRibs,
                          RareOn ? Wound.Deaf : Wound.Scarred }
                : new[] { Wound.LostLeftHand, Wound.LostRightHand, Wound.LostLeftEye, Wound.LostRightEye, Wound.CrippledLeg, Wound.BrokenNose, Wound.Scarred, Wound.Scarred, Wound.Scarred };
            Queue(h, any[MBRandom.RandomInt(any.Length)], "a battle");
        }

        private void Queue(Hero h, Wound w, string why)
        {
            if (RareOn && h == Hero.MainHero && (w == Wound.LostLeftEye && Has(h, Wound.LostRightEye) || w == Wound.LostRightEye && Has(h, Wound.LostLeftEye)))
                w = Wound.Scarred;   // the player is never blinded: the blow scars the brow over the good eye
            if (w != Wound.Scarred && Has(h, w)) return;
            if (_pending.Any(p => p.Hero == h && p.Wound == w)) return;
            _pending.Add((h, w, why));
        }

        public int Pending => _pending.Count;

        /// <summary>Within the hour: the surgeon's try, then the wound for good.</summary>
        // Face changes held while the hero's agent is on the field (combat_refresh_guard): a body-property change under a
        // live agent (Hero.ModifyHair) waits until he has none.
        private readonly List<(Hero Hero, string Tag)> _faces = new List<(Hero, string)>();

        private void FaceWhenSafe(Hero h, string tag)
        {
            if (BattleSettings.CombatRefreshGuard && OnField(h)) { _faces.Add((h, tag)); return; }
            Face(h, tag);
        }

        private static bool OnField(Hero h)
        {
            Mission m = Mission.Current;
            if (m == null || h?.CharacterObject == null) return false;
            foreach (Agent a in m.Agents)
                if (a != null && a.IsActive() && a.Character == h.CharacterObject) return true;
            return false;
        }

        private void FlushFaces()
        {
            for (int i = _faces.Count - 1; i >= 0; i--)
            {
                (Hero h, string tag) = _faces[i];
                if (h == null || !h.IsAlive) { _faces.RemoveAt(i); continue; }
                if (OnField(h)) continue;
                _faces.RemoveAt(i);
                Face(h, tag);
            }
        }

        public void ResolvePending()
        {
            if (_faces.Count > 0) FlushFaces();
            if (_pending.Count == 0) return;
            foreach ((Hero h, Wound w, string why) in _pending.ToList())
            {
                _pending.Remove((h, w, why));
                if (!h.IsAlive) continue;
                if (w != Wound.Scarred && w != Wound.BrokenNose && w != Wound.Concussion && w != Wound.BadBack && w != Wound.BrokenRibs)
                {
                    Hero surgeon = h.PartyBelongedTo?.EffectiveSurgeon;
                    float save = SurgeonOverride ?? Math.Min(0.6f, (surgeon?.GetSkillValue(DefaultSkills.Medicine) ?? 0) / 400f);
                    if (MBRandom.RandomFloat < save)
                    {
                        Saved++;
                        Tell(h, $"{(surgeon != null && surgeon != h ? surgeon.Name + " saves" : "Care saves")} {Possessive(h)} {Part(w)} after {why}.");
                        continue;
                    }
                }
                Apply(h, w, why);
            }
        }

        /// <summary>The wound for good (tests call it directly).</summary>
        public void Apply(Hero h, Wound w, string why = "a wound")
        {
            if (h == null) return;
            int had = _wounds.TryGetValue(h, out int v) ? v : 0;
            _wounds[h] = had | (int)w;
            Applied++;
            if ((w & LostHandOrArm) != 0) _adapted[h] = 0f;
            if ((w & Wound.BrokenRibs) != 0)
            {
                Hero surgeon = h.PartyBelongedTo?.EffectiveSurgeon;
                float days = 30f * (1f - Math.Min(0.5f, (surgeon?.GetSkillValue(DefaultSkills.Medicine) ?? 0) / 600f));
                _ribsHealAt[h] = (float)CampaignTime.Now.ToDays + days;
            }
            switch (w)
            {
                case Wound.Scarred:
                    _scars[h] = Scars(h) + 1;
                    FaceWhenSafe(h, "scar");
                    if (h.Clan != null && Scars(h) <= 3) GainRenownAction.Apply(h, 2f, true);
                    break;
                case Wound.LostLeftEye:
                    FaceWhenSafe(h, "blindlefteye");
                    break;
                case Wound.LostRightEye:
                    FaceWhenSafe(h, "blindrighteye");
                    break;
            }
            Tell(h, $"{h.Name} {Verb(w)} from {why}.");
            Log.Info($"combat: lasting wound -- {h.Name}: {w} ({why}); now {Describe(h)}");
        }

        /// <summary>Tests: takes a wound away.</summary>
        public void Remove(Hero h, Wound w)
        {
            if ((w & Wound.BrokenRibs) != 0) _ribsHealAt.Remove(h);
            if (h == null || !_wounds.TryGetValue(h, out int v)) return;
            v &= ~(int)w;
            if (v == 0) _wounds.Remove(h); else _wounds[h] = v;
            if ((w & Wound.Scarred) != 0) _scars.Remove(h);
        }

        private static readonly Dictionary<string, int[]> _skinTattoos = new Dictionary<string, int[]>();

        /// <summary>The face tattoos of native's human skin (gender 0 / 1) whose tags hold the tag: their places in the
        /// skin's tattoo_materials list, which is the tattoo index.</summary>
        private static int[] SkinTattoos(int gender, string tag)
        {
            string key = gender + "/" + tag;
            if (_skinTattoos.TryGetValue(key, out int[] cached)) return cached;
            var found = new List<int>();
            try
            {
                var doc = new System.Xml.XmlDocument();
                doc.Load(System.IO.Path.Combine(BasePath.Name, "Modules", "Native", "ModuleData", "skins.xml"));
                System.Xml.XmlNode skin = doc.SelectSingleNode($"//skeleton[@id='human']/skin[@gender='{gender}']") ?? doc.SelectSingleNode($"//skin[@gender='{gender}']");
                System.Xml.XmlNodeList mats = skin?.SelectNodes("tattoo_materials/tattoo_material");
                for (int i = 0; mats != null && i < mats.Count; i++)
                {
                    string tags = mats[i].Attributes?["tags"]?.Value ?? "";
                    if (tags.Split(',').Any(t => t.Trim() == tag)) found.Add(i);
                }
            }
            catch (Exception e) { Log.Info($"combat: native's skins could not be read for tattoos: {e.Message}"); }
            return _skinTattoos[key] = found.ToArray();
        }

        /// <summary>Tests: the last face change.</summary>
        public static string LastFace = "";

        /// <summary>A face tattoo with the tag (native skins: scars, blind eyes), on the hero for good.</summary>
        private static void Face(Hero h, string tag)
        {
            try
            {
                int[] options = MBBodyProperties.GetTattooIndicesByTag(h.CharacterObject.Race, h.IsFemale ? 1 : 0, h.Age, tag);
                // The engine's lookup by tag came back empty for "scar" and "blindrighteye" in game (play:lastingwounds
                // run 3), though native's skins tag them so: the index is the material's place in the skin's list.
                if (options == null || options.Length == 0) options = SkinTattoos(h.IsFemale ? 1 : 0, tag);
                FaceGenerationParams now = FaceGenerationParams.Create();
                MBBodyProperties.GetParamsFromKey(ref now, h.BodyProperties, false, false);
                // A scar on a man blind in one eye: one of the scars that keep that eye (native has blind-eye scars).
                string eye = tag == "scar" ? (Has(h, Wound.LostRightEye) ? "blindrighteye" : Has(h, Wound.LostLeftEye) ? "blindlefteye" : null) : null;
                if (eye != null) options = options.Intersect(SkinTattoos(h.IsFemale ? 1 : 0, eye)).ToArray();
                int[] other = options?.Where(i => i != now.CurrentFaceTattoo).ToArray() ?? new int[0];
                if (other.Length == 0)
                {
                    Log.Info($"combat: {h.Name}'s face ({tag}): no other tattoo (options {(options == null ? "none" : string.Join(",", options))}, his {now.CurrentFaceTattoo})");
                    return;
                }
                StaticBodyProperties before = h.StaticBodyProperties;
                int pick = other[MBRandom.RandomInt(other.Length)];
                h.ModifyHair(-1, -1, pick);
                LastFace = $"{tag}: tattoo {now.CurrentFaceTattoo} -> {pick} of {options.Length} (changed {!h.StaticBodyProperties.Equals(before)})";
                Log.Info($"combat: {h.Name}'s face -- {LastFace}");
            }
            catch (Exception e)
            {
                Log.Info($"combat: {h.Name}'s face ({tag}) failed: {e.Message}");
            }
        }

        // ---------------------------------------------------------------- adaptation

        internal void Adapt()
        {
            if (BattleSettings.CombatPhysician) TickCure();
            foreach (var kv in _ribsHealAt.ToList())
            {
                if (kv.Key == null || !kv.Key.IsAlive) { _ribsHealAt.Remove(kv.Key); continue; }
                if (CampaignTime.Now.ToDays < kv.Value) continue;
                _ribsHealAt.Remove(kv.Key);
                Remove(kv.Key, Wound.BrokenRibs);
                Tell(kv.Key, $"{kv.Key.Name}'s ribs have knit.");
            }
            foreach (Hero h in _adapted.Keys.ToList())
            {
                if (!h.IsAlive || !OneHanded(h)) { _adapted.Remove(h); continue; }
                float rate = 0.01f * (1f + h.GetSkillValue(DefaultSkills.OneHanded) / 300f);
                float was = _adapted[h];
                _adapted[h] = Math.Min(1f, was + rate);
                if (was < 1f && _adapted[h] >= 1f) Tell(h, $"{h.Name} has learned to fight with the other hand.");
            }
        }

        // ---------------------------------------------------------------- messages

        private static string Possessive(Hero h) => h == Hero.MainHero ? "your" : h.IsFemale ? "her" : "his";

        private static string Part(Wound w) =>
            w == Wound.LostLeftHand ? "left hand" : w == Wound.LostRightHand ? "right hand" : w == Wound.LostLeftEye ? "left eye" :
            w == Wound.LostRightEye ? "right eye" : w == Wound.CrippledLeg ? "leg" : w == Wound.BrokenNose ? "nose" :
            w == Wound.LostLeftArm ? "left arm" : w == Wound.LostRightArm ? "right arm" : w == Wound.LostFingers ? "fingers" :
            w == Wound.LostLeftLeg ? "left leg" : w == Wound.LostRightLeg ? "right leg" : w == Wound.BadKnee ? "knee" :
            w == Wound.LungWound ? "lung" : w == Wound.ShoulderWound ? "shoulder" : w == Wound.BadBack ? "back" :
            w == Wound.Deaf ? "hearing" : "skin";

        private static string Verb(Wound w) =>
            w == Wound.LostLeftHand ? "has lost the left hand" : w == Wound.LostRightHand ? "has lost the right hand" :
            w == Wound.LostLeftEye ? "is blind in the left eye" : w == Wound.LostRightEye ? "is blind in the right eye" :
            w == Wound.CrippledLeg ? "will limp for good" : w == Wound.BrokenNose ? "has a broken nose" :
            w == Wound.LostLeftArm ? "has lost the left arm" : w == Wound.LostRightArm ? "has lost the right arm" :
            w == Wound.LostFingers ? "has lost fingers" : w == Wound.LostLeftLeg ? "has lost the left leg below the knee" :
            w == Wound.LostRightLeg ? "has lost the right leg below the knee" : w == Wound.BadKnee ? "has a bad knee for good" :
            w == Wound.Concussion ? "is slow of thought since the blow" : w == Wound.LungWound ? "breathes short with a wounded lung" :
            w == Wound.BadBack ? "has a bad back" : w == Wound.ShoulderWound ? "has a bad shoulder" :
            w == Wound.BrokenRibs ? "has broken ribs (weeks to heal)" : w == Wound.Deaf ? "is deaf in one ear" :
            w == Wound.Burned ? "carries burn scars" : "carries a new scar";

        private static void Tell(Hero h, string text)
        {
            bool ours = h == Hero.MainHero || h.Clan == Clan.PlayerClan;
            if (!ours && h.Clan?.Kingdom != Clan.PlayerClan?.Kingdom) return;   // a stranger's wounds are news only if they are near
            InformationManager.DisplayMessage(new InformationMessage(text, ours ? Color.FromUint(0xFFE07050u) : Color.FromUint(0xFFC8B090u)));
        }

        // ---------------------------------------------------------------- the smith's prosthetics

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            if (!On) return;
            starter.AddPlayerLine("cwe_smith_hook", "weaponsmith_talk_player", "cwe_smith_fit", "{=!}Can you make me an iron hook for my lost hand? (300{GOLD_ICON})",
                () => OneHanded(Hero.MainHero) && !Wears(Hero.MainHero, HookId) && Hero.MainHero.Gold >= 300,
                () => Fit(HookId, 300));
            starter.AddPlayerLine("cwe_smith_leg", "weaponsmith_talk_player", "cwe_smith_fit", "{=!}Can you make me a wooden leg? (200{GOLD_ICON})",
                () => Has(Hero.MainHero, Wound.CrippledLeg) && !Wears(Hero.MainHero, WoodenLegId) && Hero.MainHero.Gold >= 200,
                () => Fit(WoodenLegId, 200));
            starter.AddDialogLine("cwe_smith_fitted", "cwe_smith_fit", "weaponsmith_begin", "{=!}Done. It'll take some getting used to, but it'll serve. Wear it well.", null, null);
            // A physician (COMBAT.md 7.3): a long rest in town mends a bad knee, a bad back or a crippled leg.
            starter.AddPlayerLine("cwe_physician_ask", "tavernkeeper_talk", "cwe_physician_answer",
                "{=!}Is there a physician in town who can mend an old wound? (" + CurePrice + "{GOLD_ICON}, two weeks' rest here)",
                () => BattleSettings.CombatPhysician && Curable(Hero.MainHero) != Wound.None && _cureDoneAt < 0f && Hero.MainHero.Gold >= CurePrice && Settlement.CurrentSettlement?.IsTown == true,
                StartCure);
            starter.AddDialogLine("cwe_physician_told", "cwe_physician_answer", "tavernkeeper_pretalk",
                "{=!}There's a bonesetter by the temple who knows her trade. Pay her, rest here a fortnight and keep off it -- leave early and it's all for nothing.", null, null);
        }

        /// <summary>The worst of what a physician can mend: a crippled leg, a bad knee, a bad back.</summary>
        public static Wound Curable(Hero h) =>
            Has(h, Wound.CrippledLeg) ? Wound.CrippledLeg : Has(h, Wound.BadKnee) ? Wound.BadKnee : Has(h, Wound.BadBack) ? Wound.BadBack : Wound.None;

        private void StartCure()
        {
            Settlement town = Settlement.CurrentSettlement;
            if (town == null) return;
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, CurePrice, true);
            _cureTown = town.StringId;
            _cureDoneAt = (float)CampaignTime.Now.ToDays + CureDays;
            _cureAwaySince = -1f;
            InformationManager.DisplayMessage(new InformationMessage($"The physician's cure has begun: stay in {town.Name} for {CureDays} days."));
            Log.Info($"combat: a physician's cure in {town.Name} for {Curable(Hero.MainHero)}, done on day {_cureDoneAt:F1}");
        }

        /// <summary>Daily: the cure holds while the player stays (a day away is allowed), and mends one wound at the end.</summary>
        private void TickCure()
        {
            if (_cureDoneAt < 0f) return;
            Hero h = Hero.MainHero;
            float now = (float)CampaignTime.Now.ToDays;
            bool here = MobileParty.MainParty?.CurrentSettlement?.StringId == _cureTown;
            if (!here)
            {
                if (_cureAwaySince < 0f) _cureAwaySince = now;
                else if (now - _cureAwaySince >= 1f)
                {
                    _cureDoneAt = -1f;
                    _cureTown = "";
                    InformationManager.DisplayMessage(new InformationMessage("You left before the cure was done: the physician's work is lost."));
                    return;
                }
                return;
            }
            _cureAwaySince = -1f;
            if (now < _cureDoneAt) return;
            Wound w = Curable(h);
            _cureDoneAt = -1f;
            _cureTown = "";
            if (w == Wound.None) return;
            Remove(h, w);
            Tell(h, $"The physician's cure is done: {Possessive(h)} {Part(w)} is mended.");
            Log.Info($"combat: a physician mended {h.Name}'s {w}");
        }

        /// <summary>The smith's work: paid, and in the player's bags to wear.</summary>
        public static bool Fit(string itemId, int price)
        {
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(itemId);
            if (item == null) { Log.Info($"combat: no item {itemId} (ModuleData/cwe_items.xml)"); return false; }
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price, true);
            MobileParty.MainParty.ItemRoster.AddToCounts(item, 1);
            InformationManager.DisplayMessage(new InformationMessage($"The smith fits you with {item.Name}: wear it from the inventory."));
            return true;
        }

        // ---------------------------------------------------------------- patches (campaign side)

        private static bool _patched;

        public static void Patch(Harmony h)
        {
            if (_patched || h == null || !On) return;
            _patched = true;
            void P(System.Reflection.MethodBase m, string post, string name)
            {
                try
                {
                    if (m == null) throw new MissingMethodException(name);
                    h.Patch(m, postfix: new HarmonyMethod(typeof(LastingWounds).GetMethod(post, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
                    CombatMechanics.Patched.Add(name);
                }
                catch (Exception e) { Log.Info($"combat: FAILED to patch {name}: {e.Message}"); }
            }
            P(AccessTools.Method(typeof(Helpers.CharacterHelper), "CanUseItem", new[] { typeof(BasicCharacterObject), typeof(EquipmentElement), typeof(TextObject).MakeByRefType() }),
              nameof(CanUseItemPostfix), "CharacterHelper.CanUseItem");
            // The campaign's own diplomacy model (a DLC's may override native's: play:lastingwounds run 2, the default's
            // postfix never ran), the method its type actually runs.
            Type diplomacy = Campaign.Current?.Models?.DiplomacyModel?.GetType() ?? AccessTools.TypeByName("TaleWorlds.CampaignSystem.GameComponents.DefaultDiplomacyModel");
            System.Reflection.MethodInfo relation = diplomacy?.GetMethod("GetEffectiveRelationChange", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            P(relation, nameof(RelationPostfix), $"{relation?.DeclaringType?.Name}.GetEffectiveRelationChange");
            P(AccessTools.Method(AccessTools.TypeByName("TaleWorlds.CampaignSystem.ViewModelCollection.Encyclopedia.Pages.EncyclopediaHeroPageVM"), "Refresh"),
              nameof(EncyclopediaPostfix), "EncyclopediaHeroPageVM.Refresh");
            // A lasting concussion: he learns a little slower (the hero's learning rate, as native's skill XP reads it).
            P(AccessTools.Method(typeof(HeroDeveloper), nameof(HeroDeveloper.GetFocusFactor)), nameof(FocusFactorPostfix), "HeroDeveloper.GetFocusFactor");
        }

        internal static void FocusFactorPostfix(HeroDeveloper __instance, ref float __result)
        {
            if (MoreOn && Has(__instance?.Hero, Wound.Concussion)) __result *= 0.9f;
        }

        /// <summary>The inventory's "can he use it": no two-handed weapon, bow or crossbow for a one-handed hero; no shield
        /// unless he wears the hook.</summary>
        internal static void CanUseItemPostfix(BasicCharacterObject currentCharacter, EquipmentElement itemRosterElement, ref TextObject reason, ref bool __result)
        {
            if (!__result || !On || !(currentCharacter is CharacterObject c) || c.HeroObject == null || !OneHanded(c.HeroObject)) return;
            if (!NeedsTwoHands(itemRosterElement.Item, c.HeroObject)) return;
            __result = false;
            reason = new TextObject("{=!}With one hand, he can't use this.");
        }

        public static bool NeedsTwoHands(ItemObject item, Hero h)
        {
            if (item?.WeaponComponent == null) return false;
            WeaponComponentData w = item.WeaponComponent.PrimaryWeapon;
            if (w == null) return false;
            if (Has(h, LostArm))
            {
                // From the elbow: no shield even on a hook, and no ranged weapon at all (COMBAT.md 7.5).
                if (w.IsShield || w.IsRangedWeapon || w.IsConsumable && !w.IsMeleeWeapon) return true;
            }
            if (w.IsShield) return !Wears(h, HookId);
            return w.IsTwoHanded || w.IsBow || w.IsCrossBow || item.ItemType == ItemObject.ItemTypeEnum.TwoHandedWeapon ||
                   (w.WeaponFlags & WeaponFlags.NotUsableWithOneHand) != 0;
        }

        /// <summary>A broken nose or scars: lords who value courage warm a little faster, the rest a little slower.</summary>
        internal static void RelationPostfix(Hero originalHero, Hero originalGainedRelationWith, int relationChange, ref int __result)
        {
            if (!On || __result <= 0) return;
            Hero marked = Marked(originalHero) ? originalHero : Marked(originalGainedRelationWith) ? originalGainedRelationWith : null;
            if (marked == null) return;
            Hero other = marked == originalHero ? originalGainedRelationWith : originalHero;
            int valor = other?.GetTraitLevel(DefaultTraits.Valor) ?? 0;
            __result = (int)Math.Round(__result * (valor > 0 ? 1.15f : 0.9f));
        }

        private static bool Marked(Hero h) => h != null && (Has(h, Wound.BrokenNose) || Scars(h) >= 2);

        /// <summary>The encyclopedia's hero page: a "Wounds" line.</summary>
        internal static void EncyclopediaPostfix(object __instance)
        {
            if (!On || __instance == null) return;
            try
            {
                var hero = Traverse.Create(__instance).Field("_hero").GetValue<Hero>();
                string text = Describe(hero);
                if (string.IsNullOrEmpty(text)) return;
                var stats = Traverse.Create(__instance).Property("Stats").GetValue() as System.Collections.IList;
                Type pair = AccessTools.TypeByName("TaleWorlds.Core.ViewModelCollection.Generic.StringPairItemVM") ?? AccessTools.TypeByName("StringPairItemVM");
                if (stats == null || pair == null) return;
                System.Reflection.ConstructorInfo ctor = pair.GetConstructors().OrderBy(c => c.GetParameters().Length).FirstOrDefault(c => c.GetParameters().Length >= 2);
                if (ctor == null) return;
                object[] args = ctor.GetParameters().Select((p, i) => i == 0 ? "Wounds:" : i == 1 ? (object)text : (p.HasDefaultValue ? p.DefaultValue : null)).ToArray();
                stats.Add(ctor.Invoke(args));
            }
            catch (Exception e) { Log.Info($"combat: the encyclopedia's wound line failed: {e.Message}"); }
        }
    }
}
