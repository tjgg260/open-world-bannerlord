using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Native's engage decision sees how fast the player really goes (party_pursuit_real_speed, only with party_pursuit). Its
    /// DefaultMobilePartyAIModel (War Sails' model calls it as its base) weighs chasing by the main party's model speed, from
    /// its roster: a lone hero with a horse in his equipment counts as 5.97 while he walks, so slower parties would come
    /// for him only inside 2.5 map units, and a 50-man party counts as slow while its leader gallops off alone.
    /// <para>The value itself is left alone, only the two readers in that decision see otherwise, by transpiler. Other
    /// readers need the model speed: MobileParty.CalculateSpeed (parties escorting the player, an army's members), the
    /// main party's tracks (MapTracksCampaignBehavior) and Scouting XP (DefaultSkillLevelingManager.OnTraverseTerrain).
    /// Deliberately not changed either: the flight's reasoning (MobilePartyAi: which way to run, for what gate), where a
    /// quick change of pace would throw parties about; and AiEngagePartyBehavior, the hourly plan of whom to hunt across
    /// 22 map units, where the speed of this moment means nothing and its ratio^4 would have armies swarm a man who stopped
    /// to look at a tree. Native's reasoning on nearness, strength, stance and initiative stays: within 2.5 map units a
    /// hostile stronger party still goes for a galloping rider.</para>
    /// <para>The comparison stays in the chaser's own units: <see cref="PartyPursuit.ChaseSpeed"/> says what a campaign speed
    /// is worth in metres a second for this party, so the player reads as its speed x (his m/s / its chase m/s), and "am I
    /// faster" comes out the same as what the chase will do. PartyPursuit publishes the real speed, 3 s smoothed, on the main thread.
    /// With the switch off the readers get native's value untouched.</para>
    /// </summary>
    public static class PursuitAi
    {
        /// <summary>Native divides by it nearby: a standing player is not speed 0.</summary>
        private const float Floor = 0.1f;

        private static readonly AccessTools.FieldRef<MobileParty, float> LastSpeed = AccessTools.FieldRefAccess<MobileParty, float>("_lastCalculatedSpeed");
        private static readonly MethodInfo BaseGetter = AccessTools.PropertyGetter(typeof(MobileParty), nameof(MobileParty.LastCalculatedBaseSpeed));
        private static readonly FieldInfo SpeedField = AccessTools.Field(typeof(MobileParty), "_lastCalculatedSpeed");

        public static bool Patched { get; private set; }

        public static void Apply(Harmony h)
        {
            try
            {
                Type model = typeof(DefaultMobilePartyAIModel);
                h.Patch(AccessTools.Method(model, "CalculateInitiativeScoresForEnemy"), transpiler: new HarmonyMethod(typeof(PursuitAi), nameof(ScoresTranspiler)));
                h.Patch(AccessTools.Method(model, "GetInitiativeDistanceForAttack"), transpiler: new HarmonyMethod(typeof(PursuitAi), nameof(DistanceTranspiler)));
                GameplayHost.Patched.Add("DefaultMobilePartyAIModel.CalculateInitiativeScoresForEnemy, GetInitiativeDistanceForAttack (transpilers, party_pursuit_real_speed)");
                Patched = true;
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"party_pursuit_real_speed: {e.Message}");
                Log.Info($"pursuit: FAILED to patch native's engage decision: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>mobileParty.LastCalculatedBaseSpeed - enemyParty.LastCalculatedBaseSpeed: the second read (mobileParty lives
        /// in a closure there, so the two instructions that load it are copied from the first).</summary>
        private static IEnumerable<CodeInstruction> ScoresTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = instructions.ToList();
            int done = 0;
            for (int i = 4; i < code.Count; i++)
            {
                if (!code[i].Calls(BaseGetter) || !code[i - 1].IsLdarg(2) || !code[i - 2].Calls(BaseGetter)) continue;
                CodeInstruction[] replaced =
                {
                    new CodeInstruction(code[i - 4].opcode, code[i - 4].operand),
                    new CodeInstruction(code[i - 3].opcode, code[i - 3].operand),
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PursuitAi), nameof(SeenBaseSpeed))),
                };
                code.RemoveAt(i);
                code.InsertRange(i, replaced);
                done++;
            }
            if (done != 1) throw new InvalidOperationException($"CalculateInitiativeScoresForEnemy: {done} reads of the enemy's base speed where 1 was expected (game update?)");
            return code;
        }

        /// <summary>enemyParty._lastCalculatedSpeed, twice: the range shrinks against a faster enemy.</summary>
        private static IEnumerable<CodeInstruction> DistanceTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = instructions.ToList();
            int done = 0;
            for (int i = 1; i < code.Count; i++)
            {
                if (!code[i].LoadsField(SpeedField) || !code[i - 1].IsLdarg(2)) continue;
                code[i] = new CodeInstruction(OpCodes.Ldarg_1);
                code.Insert(i + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PursuitAi), nameof(SeenFinalSpeed))));
                done++;
            }
            if (done != 2) throw new InvalidOperationException($"GetInitiativeDistanceForAttack: {done} reads of the enemy's speed where 2 were expected (game update?)");
            return code;
        }

        // (Public: called from native's transpiled code. In the campaign's AI tick, Campaign.PartiesThink on the main thread;
        // the fields read are the ones native's own model reads there, nothing is written.)
        public static float SeenBaseSpeed(MobileParty enemy, MobileParty self)
        {
            float real = PartyPursuit.RealSpeedForAi;
            return real >= 0f && enemy == MobileParty.MainParty ? Math.Max(Floor, self.LastCalculatedBaseSpeed * real / ChaseOf(self)) : enemy.LastCalculatedBaseSpeed;
        }

        public static float SeenFinalSpeed(MobileParty enemy, MobileParty self)
        {
            float real = PartyPursuit.RealSpeedForAi;
            return real >= 0f && enemy == MobileParty.MainParty ? Math.Max(Floor, LastSpeed(self) * real / ChaseOf(self)) : LastSpeed(enemy);
        }

        private static float ChaseOf(MobileParty self) => Math.Max(0.1f, PartyPursuit.ChaseSpeedForAi(LastSpeed(self), self));

        /// <summary>Tests: how the player reads to this party now, in its own base speed.</summary>
        public static float TestSeenBase(MobileParty self) => SeenBaseSpeed(MobileParty.MainParty, self);
    }
}
