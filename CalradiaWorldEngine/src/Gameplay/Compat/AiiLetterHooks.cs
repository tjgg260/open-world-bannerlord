using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-160, AI Influence's letters carried (tools/design/LIVING_LETTERS.md; switch living_letters_aii). The user, 12-06: "I've
    /// already had approval" (AI Influence's author agreed to our deeper integration). AI Influence 7.1.3's member names are
    /// obfuscated; its type names are not. Each hook is found here at run time by three things together: its declaring type
    /// (NPCInitiativeSystem), its parameter types, and a marker string its IL loads (tools/re/aii_letters_scan.ps1 and
    /// aii_letters_shape.ps1 found them offline). A hook not found is one log line, and that piece falls back.
    /// <list type="bullet">
    /// <item><b>H1</b> (PendingPlayerLetter) "Delivering player's letter to": the letter reaches the NPC and his AI writes a reply.
    /// We call it at our bearer's arrival.</item>
    /// <item><b>H2</b> (Hero, String, Single) "Scheduled response from": the reply is scheduled. Prefix: a reply our bearer waits for
    /// is taken (Couriers.AiiReplyCame) and AI Influence posts no notice of its own.</item>
    /// <item><b>H3</b> (Hero, String) "AIInfluence_Letter_NoticeDescription": the letter notice is posted. We call it at the hand-over;
    /// prefix: a letter we didn't release ourselves is held for a bearer (Couriers.AiiHold).</item>
    /// </list>
    /// </summary>
    internal static class AiiLetterHooks
    {
        public const string SystemType = "AIInfluence.NPCInitiativeSystem", LetterType = "AIInfluence.PendingPlayerLetter",
                            BehaviorType = "AIInfluence.AIInfluenceBehavior";
        public const string H1Marker = "Delivering player's letter to", H2Marker = "Scheduled response from", H3Marker = "AIInfluence_Letter_NoticeDescription";

        private static Type _sys, _letter, _beh;
        private static MethodInfo _h1, _h2, _h3, _getBeh;
        private static FieldInfo _sysField;
        private static bool _applied;
        [ThreadStatic] private static bool _passing;

        public static bool H1 => _h1 != null;
        public static bool H2 => _h2 != null;
        public static bool H3 => _h3 != null;
        /// <summary>All three hooks and the system instance's field were found.</summary>
        public static bool Ready => _h1 != null && _h2 != null && _h3 != null && _sysField != null && _getBeh != null;
        public static string Found { get; private set; } = "not looked";
        public static int Delivered, Posted, Taken, Held;

        public static bool Loaded => AccessTools.TypeByName(SystemType) != null;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null || !BattleSettings.LivingLettersAii) return;
            _applied = true;
            try
            {
                _sys = AccessTools.TypeByName(SystemType);
                _letter = AccessTools.TypeByName(LetterType);
                _beh = AccessTools.TypeByName(BehaviorType);
                if (_sys == null || _letter == null || _beh == null) { Found = "types missing"; Log.Info("aii letters: AI Influence's letter types are not there; the fallback carries letters"); return; }
                const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                foreach (MethodInfo m in _sys.GetMethods(all))
                {
                    Type[] ps;
                    try { ps = m.GetParameters().Select(p => p.ParameterType).ToArray(); } catch (Exception) { continue; }
                    if (_h1 == null && ps.Length == 1 && ps[0] == _letter && LoadsString(m, H1Marker)) _h1 = m;
                    else if (_h2 == null && ps.Length == 3 && ps[0] == typeof(Hero) && ps[1] == typeof(string) && ps[2] == typeof(float) && LoadsString(m, H2Marker)) _h2 = m;
                    else if (_h3 == null && ps.Length == 2 && ps[0] == typeof(Hero) && ps[1] == typeof(string) && LoadsString(m, H3Marker)) _h3 = m;
                }
                _sysField = _beh.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).FirstOrDefault(f => f.FieldType == _sys);
                MethodInfo get = typeof(Campaign).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == "GetCampaignBehavior" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                _getBeh = get?.MakeGenericMethod(_beh);
                if (_h2 != null && _h3 != null)
                {
                    h.Patch(_h2, prefix: new HarmonyMethod(typeof(AiiLetterHooks), nameof(H2Prefix)));
                    h.Patch(_h3, prefix: new HarmonyMethod(typeof(AiiLetterHooks), nameof(H3Prefix)));
                }
                else { _h2 = null; _h3 = null; }   // (one without the other could swallow a reply: neither is patched)
                Found = $"H1 {H1}, H2 {H2}, H3 {H3}, system field {_sysField != null}";
                Log.Info($"aii letters: {Found}{(Ready ? "" : " -- the fallback carries letters")}");
            }
            catch (Exception ex)
            {
                _h1 = _h2 = _h3 = null;
                Found = "failed: " + ex.GetType().Name;
                Log.Info($"aii letters: finding the hooks failed ({ex.GetType().Name}: {ex.Message}); the fallback carries letters");
            }
        }

        /// <summary>Whether the method's IL loads a string containing the marker (ldstr 0x72 with a user-string token 0x70......).</summary>
        private static bool LoadsString(MethodInfo m, string marker)
        {
            byte[] il;
            try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch (Exception) { return false; }
            if (il == null) return false;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x72 || il[i + 4] != 0x70) continue;
                try
                {
                    string s = m.Module.ResolveString(BitConverter.ToInt32(il, i + 1));
                    if (s != null && s.IndexOf(marker, StringComparison.Ordinal) >= 0) return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        private static object System()
        {
            object beh = _getBeh?.Invoke(Campaign.Current, null);
            return beh == null ? null : _sysField?.GetValue(beh);
        }

        private static void Set(object o, string prop, object value)
        {
            PropertyInfo p = AccessTools.Property(o.GetType(), prop);
            if (p != null && p.GetSetMethod(true) != null) { p.SetValue(o, value); return; }
            FieldInfo f = AccessTools.Field(o.GetType(), $"<{prop}>k__BackingField");
            if (f == null) throw new MissingMemberException(o.GetType().Name, prop);
            f.SetValue(o, value);
        }

        /// <summary>H1: our letter reaches him through AI Influence's own delivery (his memory takes it; his AI writes a reply).
        /// No gold and no travel delay: our bearer was the journey. False: not done (the fallback applies).</summary>
        public static bool Deliver(Hero to, string text)
        {
            if (!Ready || to == null) return false;
            try
            {
                object sys = System();
                if (sys == null) return false;
                object letter = Activator.CreateInstance(_letter);
                Set(letter, "TargetNPCStringId", to.StringId);
                Set(letter, "PlayerMessage", text);
                Set(letter, "SentTime", CampaignTime.Now);
                Set(letter, "ExpectedArrivalTime", CampaignTime.Now);
                Set(letter, "Distance", 0f);
                _h1.Invoke(sys, new[] { letter });
                Delivered++;
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"aii letters: handing {to.Name} our letter failed ({(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}); the fallback applies");
                return false;
            }
        }

        /// <summary>H3: AI Influence's own letter notice, posted now (passes our hold). False: not shown.</summary>
        public static bool Post(Hero from, string text)
        {
            if (_h3 == null || from == null || string.IsNullOrEmpty(text)) return false;
            try
            {
                object sys = System();
                if (sys == null) return false;
                _passing = true;
                _h3.Invoke(sys, new object[] { from, text });
                Posted++;
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"aii letters: posting {from.Name}'s letter failed: {(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}");
                return false;
            }
            finally { _passing = false; }
        }

        /// <summary>H2 prefix (any thread): a reply our bearer waits for is taken; false keeps AI Influence from scheduling its own notice.</summary>
        public static bool H2Prefix(Hero __0, string __1)
        {
            try
            {
                bool pass = Knowledge.Couriers.AiiReplyCame(__0?.StringId, __1);
                if (!pass) Taken++;
                return pass;
            }
            catch (Exception) { return true; }
        }

        /// <summary>H3 prefix: a letter we didn't release ourselves is held for a bearer; false while it is held.</summary>
        public static bool H3Prefix(Hero __0, string __1)
        {
            if (_passing) return true;
            try
            {
                bool held = Knowledge.Couriers.AiiHold(__0, __1);
                if (held) Held++;
                return !held;
            }
            catch (Exception ex)
            {
                Log.Info($"aii letters: holding a letter failed, shown at once: {ex.GetType().Name}: {ex.Message}");
                return true;
            }
        }
    }
}
