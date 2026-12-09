using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Pb
{
    /// <summary>R-141: Persistent Bannerlord's guns and cannon in play (pb_gun_company, pb_late_era, pb_bombard; each also
    /// needs pb_assets). The player moment: "In a harbour town's tavern sits a captain of strange sell-swords from over the
    /// sea. Hire them, and their first volley is a thunderclap and a bank of white smoke that breaks the charge; then they
    /// stand helpless for half a minute ramming the next ball home." The items and troops are data in the companion module
    /// (pb_r141_guns.xml, pb_r141_troops.xml, loaded always and inert); this file is all that gives or fires them.
    /// <list type="bullet">
    /// <item><b>Firing</b> is native's: a Musket-class item with a crossbow's usage, PB's release and reload clips
    /// (pb_r141_gun_*). Native has no gun sound or smoke, so <see cref="PbShots"/> adds them on each shot (PB's four
    /// handgonne shots, PB's pb_musket_effect particles), and the fright: enemies near the shooter lose morale.</item>
    /// <item><b>The company</b>: a postfix on RecruitmentCampaignBehavior.UpdateCurrentMercenaryTroopAndCount. When native
    /// has just re-rolled a big town's tavern mercenaries, sometimes they are the Sulphur Company instead.</item>
    /// <item><b>Late era</b>: crossbowmen of tier 3+ carry guns (their equipment at game start), towns stock guns and balls.</item>
    /// <item><b>Balance</b>: the guns' speed and damage are scaled to the crossbows actually loaded, so RBM's changes carry over.</item>
    /// <item><b>Bombard</b>: <see cref="FireBombard"/> is the shot (bang and smoke) for the siege works' cannon (R-136 places it).</item>
    /// </list></summary>
    public static class PbArms
    {
        public static readonly string[] Guns = { "pb141_handgonne", "pb141_early_arquebus", "pb141_arquebus" };
        public const string Balls = "pb141_bullets";
        public static readonly string[] Company = { "pb141_handgonner", "pb141_arquebusier", "pb141_master_gunner" };

        public static bool GunsOn => BattleSettings.PbGunCompany || BattleSettings.PbLateEra;

        // ------------------------------------------------------------------ load and game start

        public static void Apply(Harmony h)
        {
            MethodInfo m = AccessTools.Method(typeof(RecruitmentCampaignBehavior), "UpdateCurrentMercenaryTroopAndCount");
            _getData = AccessTools.Method(typeof(RecruitmentCampaignBehavior), "GetMercenaryData");
            if (m == null || _getData == null) { Log.Info("pb_gun_company: RecruitmentCampaignBehavior's mercenary methods not found; no company"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(PbArms), nameof(MercPrefix)), postfix: new HarmonyMethod(typeof(PbArms), nameof(MercPostfix)));
        }

        private static MethodInfo _getData;
        private static readonly Dictionary<string, (int speed, int damage)> Original = new Dictionary<string, (int, int)>();

        /// <summary>The items and troops are loaded (OnGameInitializationFinished): scale the guns, arm the late era.</summary>
        public static void OnGameInitializationFinished()
        {
            if (!GunsOn && !BattleSettings.PbBombard) return;
            if (GunsOn) Balance();
            if (BattleSettings.PbLateEra) LateEraTroops();
        }

        private static void Balance()
        {
            float speed = 0f, damage = 0f; int n = 0;
            foreach (ItemObject it in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                WeaponComponentData w = it.PrimaryWeapon;
                if (w == null || w.WeaponClass != WeaponClass.Crossbow || it.StringId.StartsWith("pb", StringComparison.Ordinal)) continue;
                speed += w.MissileSpeed; damage += w.ThrustDamage; n++;
            }
            if (n == 0) { Log.Info("pb guns: no crossbows loaded; guns keep their own numbers"); return; }
            var (ks, kd) = PbRules.GunScale(speed / n, damage / n);
            PropertyInfo ps = AccessTools.Property(typeof(WeaponComponentData), nameof(WeaponComponentData.MissileSpeed));
            PropertyInfo pd = AccessTools.Property(typeof(WeaponComponentData), nameof(WeaponComponentData.ThrustDamage));
            foreach (string id in Guns)
            {
                WeaponComponentData w = MBObjectManager.Instance.GetObject<ItemObject>(id)?.PrimaryWeapon;
                if (w == null) { Log.Info("pb guns: no item " + id + " (companion not loaded?)"); continue; }
                if (!Original.TryGetValue(id, out var o)) Original[id] = o = (w.MissileSpeed, w.ThrustDamage);
                ps.SetValue(w, (int)Math.Round(o.speed * ks));
                pd.SetValue(w, (int)Math.Round(o.damage * kd));
            }
            Log.Info($"pb guns: {n} crossbows loaded, mean speed {speed / n:F0} damage {damage / n:F0}: guns scaled x{ks:F2} speed, x{kd:F2} damage");
        }

        private static void LateEraTroops()
        {
            ItemObject balls = MBObjectManager.Instance.GetObject<ItemObject>(Balls);
            if (balls == null) return;
            int troops = 0;
            foreach (CharacterObject c in MBObjectManager.Instance.GetObjectTypeList<CharacterObject>())
            {
                if (c.IsHero) continue;
                string gunId = PbRules.LateEraGun(c.Tier);
                ItemObject gun = gunId != null ? MBObjectManager.Instance.GetObject<ItemObject>(gunId) : null;
                if (gun == null) continue;
                bool any = false;
                foreach (Equipment e in c.BattleEquipments)
                {
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                    {
                        ItemObject it = e[i].Item;
                        if (it?.PrimaryWeapon == null) continue;
                        if (it.PrimaryWeapon.WeaponClass == WeaponClass.Crossbow) { e[i] = new EquipmentElement(gun); any = true; }
                        else if (it.PrimaryWeapon.WeaponClass == WeaponClass.Bolt) e[i] = new EquipmentElement(balls);
                    }
                }
                if (any) troops++;
            }
            Log.Info($"pb_late_era: {troops} crossbow troop lines of tier 3+ now carry guns");
        }

        // ------------------------------------------------------------------ the company in a tavern

        private static void MercPrefix(RecruitmentCampaignBehavior __instance, Town town, bool forceUpdate, out bool __state)
        {
            __state = false;
            if (!BattleSettings.PbGunCompany || town == null) return;
            try
            {
                var data = _getData.Invoke(__instance, new object[] { town }) as RecruitmentCampaignBehavior.TownMercenaryData;
                __state = forceUpdate || data == null || !data.HasAvailableMercenary();   // native is about to re-roll
            }
            catch (Exception) { __state = false; }
        }

        private static void MercPostfix(RecruitmentCampaignBehavior __instance, Town town, bool __state)
        {
            if (!__state || town == null) return;
            if (!PbRules.CompanyHere(town.IsTown, town.Prosperity, MBRandom.RandomFloat)) return;
            CharacterObject troop = MBObjectManager.Instance.GetObject<CharacterObject>(Company[PbRules.CompanyTier(town.Prosperity, MBRandom.RandomFloat)]);
            if (troop == null) return;
            var data = _getData.Invoke(__instance, new object[] { town }) as RecruitmentCampaignBehavior.TownMercenaryData;
            if (data == null) return;
            int n = PbRules.CompanyCount(MBRandom.RandomFloat);
            data.ChangeMercenaryType(troop, n);
            Log.Info($"pb_gun_company: {n} {troop.StringId} in {town.Name}'s tavern");
        }

        // ------------------------------------------------------------------ shots

        private static readonly int[] _shotSounds = new int[8];
        private static bool _soundsRead;

        private static int Sound(bool cannon, int k)
        {
            if (!_soundsRead)
            {
                for (int i = 0; i < 4; i++)
                {
                    _shotSounds[i] = SoundEvent.GetEventIdFromString("pbHandGonneShotHeavy" + (i + 1));
                    _shotSounds[4 + i] = SoundEvent.GetEventIdFromString("pbCannonShotHeavy" + (i + 1));
                }
                _soundsRead = true;
            }
            return _shotSounds[(cannon ? 4 : 0) + (k & 3)];
        }

        /// <summary>The bombard's shot, for the siege works' cannon (R-136): PB's cannon bang and a big plume at the muzzle.</summary>
        public static void FireBombard(Mission mission, Vec3 muzzle, Vec3 forward)
        {
            if (!BattleSettings.PbBombard || mission?.Scene == null) return;
            mission.MakeSound(Sound(true, MBRandom.RandomInt(4)), muzzle, false, true, -1, -1);
            PbShots.Current?.Smoke(muzzle, forward, 3.5f);
        }

        /// <summary>Each gun shot's bang, smoke and fright, in any mission (battles, the open world, sieges).</summary>
        public sealed class PbShots : MissionLogic
        {
            public static PbShots Current { get; private set; }
            private const float SmokeSeconds = 7f;
            private readonly List<(GameEntity e, float until)> _smoke = new List<(GameEntity, float)>();
            private readonly Dictionary<int, float> _frightUntil = new Dictionary<int, float>();
            private readonly MBList<Agent> _near = new MBList<Agent>();
            private bool _prefab;
            private int _shots, _frightened, _smokes;

            public override void OnBehaviorInitialize()
            {
                base.OnBehaviorInitialize();
                Current = this;
                _prefab = GameEntity.PrefabExists("pb_musket_effect");
            }

            public override void OnAgentShootMissile(Agent shooterAgent, EquipmentIndex weaponIndex, Vec3 position, Vec3 velocity, Mat3 orientation, bool hasRigidBody, int forcedMissileIndex)
            {
                if (shooterAgent == null || weaponIndex == EquipmentIndex.None) return;
                ItemObject item = shooterAgent.Equipment[weaponIndex].Item;
                if (item?.PrimaryWeapon == null || item.PrimaryWeapon.WeaponClass != WeaponClass.Musket) return;
                _shots++;
                Mission.MakeSound(Sound(false, MBRandom.RandomInt(4)), position, false, true, shooterAgent.Index, -1);
                Smoke(position, velocity.NormalizedCopy(), 1f);
                Fright(shooterAgent, position);
            }

            public void Smoke(Vec3 at, Vec3 forward, float scale)
            {
                if (!_prefab || Mission.Scene == null) return;
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = at;
                if (forward.LengthSquared > 1e-4f) { f.rotation.f = forward; f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis(); }
                if (scale != 1f) f.rotation.ApplyScaleLocal(scale);
                GameEntity e = GameEntity.Instantiate(Mission.Scene, "pb_musket_effect", f);
                if (e != null) { _smoke.Add((e, Mission.CurrentTime + SmokeSeconds)); _smokes++; }
            }

            private void Fright(Agent shooter, Vec3 at)
            {
                float now = Mission.CurrentTime;
                Mission.GetNearbyAgents(at.AsVec2, PbRules.FrightRadius, _near);
                for (int i = 0; i < _near.Count; i++)
                {
                    Agent a = _near[i];
                    if (a == null || !a.IsHuman || !a.IsActive() || a.IsMainAgent || a.Team == null || shooter.Team == null || !a.Team.IsEnemyOf(shooter.Team)) continue;
                    if (_frightUntil.TryGetValue(a.Index, out float until) && until > now) continue;
                    float d = PbRules.Fright(a.Position.Distance(at));
                    if (d >= 0f) continue;
                    a.ChangeMorale(d);
                    _frightened++;
                    _frightUntil[a.Index] = now + PbRules.FrightCooldown;
                }
                _near.Clear();
            }

            public override void OnMissionTick(float dt)
            {
                if (_smoke.Count == 0) return;
                float now = Mission.CurrentTime;
                for (int i = _smoke.Count - 1; i >= 0; i--)
                {
                    if (_smoke[i].until > now) continue;
                    GameEntity e = _smoke[i].e;
                    _smoke.RemoveAt(i);
                    if (e != null && e.Scene != null) e.Remove(0);
                }
            }

            protected override void OnEndMission()
            {
                base.OnEndMission();
                if (_shots > 0 || _smokes > 0) Log.Info($"pb guns: {_shots} gun shots, {_smokes} smoke plumes, {_frightened} enemies frightened this mission (prefab {(_prefab ? "found" : "MISSING")})");
                _smoke.Clear();
                _frightUntil.Clear();
                if (Current == this) Current = null;
            }
        }

        // ------------------------------------------------------------------ late-era markets

        /// <summary>Late era: a town's market keeps a few guns and balls (by prosperity), checked once a day.</summary>
        public sealed class LateEraMarkets : CampaignBehaviorBase
        {
            public override void RegisterEvents() => CampaignEvents.DailyTickTownEvent.AddNonSerializedListener(this, Daily);
            public override void SyncData(IDataStore dataStore) { }

            private static void Daily(Town town)
            {
                if (!BattleSettings.PbLateEra || town?.Owner?.ItemRoster == null) return;
                int want = PbRules.LateEraStock(town.Prosperity);
                if (want == 0) return;
                ItemRoster r = town.Owner.ItemRoster;
                foreach (string id in Guns) Top(r, id, want);
                Top(r, Balls, want * 4);
            }

            private static void Top(ItemRoster r, string id, int want)
            {
                ItemObject it = MBObjectManager.Instance.GetObject<ItemObject>(id);
                if (it == null) return;
                int have = r.GetItemNumber(it);
                if (have < want) r.AddToCounts(it, want - have);
            }
        }
    }
}
