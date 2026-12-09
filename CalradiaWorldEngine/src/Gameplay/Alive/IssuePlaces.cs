using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// board_valley_jobs (D085): the places a native issue names, as scene points -- every Settlement, Town, Village, Hero and
    /// MobileParty the issue object holds in its own fields (and in lists of them), down its class chain. Native issues keep
    /// their targets in fields of their own (an escort's destination town, a scout's list of garrisons), and there is no common
    /// accessor, so the fields are read; the field list is found once per issue type. Read when a board is read (a player's
    /// action), never per frame.
    /// </summary>
    public static class IssuePlaces
    {
        private static readonly Dictionary<Type, FieldInfo[]> Fields = new Dictionary<Type, FieldInfo[]>();

        private static bool Wanted(Type t) =>
            typeof(Settlement).IsAssignableFrom(t) || typeof(Town).IsAssignableFrom(t) || typeof(Village).IsAssignableFrom(t) ||
            typeof(Hero).IsAssignableFrom(t) || typeof(MobileParty).IsAssignableFrom(t) ||
            (typeof(IEnumerable).IsAssignableFrom(t) && t != typeof(string));

        private static FieldInfo[] FieldsOf(Type type)
        {
            if (Fields.TryGetValue(type, out FieldInfo[] known)) return known;
            var list = new List<FieldInfo>();
            for (Type t = type; t != null && t != typeof(IssueBase) && t != typeof(object); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (Wanted(f.FieldType)) list.Add(f);
            FieldInfo[] arr = list.ToArray();
            Fields[type] = arr;
            return arr;
        }

        /// <summary>The issue's places as scene points (the issue owner's own place is left out: the board is his).</summary>
        public static List<(float X, float Y)> Of(IssueBase issue)
        {
            var points = new List<(float X, float Y)>();
            if (issue == null) return points;
            foreach (FieldInfo f in FieldsOf(issue.GetType()))
            {
                object v;
                try { v = f.GetValue(issue); }
                catch (Exception) { continue; }
                if (v == null) continue;
                if (v is IEnumerable e && !(v is string))
                {
                    int n = 0;
                    foreach (object o in e) { if (n++ > 64) break; Add(points, o, issue); }
                }
                else Add(points, v, issue);
            }
            return points;
        }

        private static void Add(List<(float X, float Y)> points, object o, IssueBase issue)
        {
            Vec2? map = null;
            switch (o)
            {
                case Settlement s: map = s.Position.ToVec2(); break;
                case Town t: map = t.Settlement?.Position.ToVec2(); break;
                case Village v: map = v.Settlement?.Position.ToVec2(); break;
                case Hero h when h != issue.IssueOwner:
                    Settlement hs = h.CurrentSettlement;
                    if (hs != null) map = hs.Position.ToVec2();
                    else if (h.PartyBelongedTo != null) map = h.PartyBelongedTo.Position.ToVec2();
                    break;
                case MobileParty p: map = p.Position.ToVec2(); break;
            }
            if (!map.HasValue || !map.Value.IsValid) return;
            Vec2 scene = LivingWorld.MapToScene(map.Value);
            points.Add((scene.x, scene.y));
        }
    }
}
