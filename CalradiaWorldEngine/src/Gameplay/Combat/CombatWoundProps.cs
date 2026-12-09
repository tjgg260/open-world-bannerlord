using System;
using System.Globalization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Rigid stand-ins for lasting wounds (combat_wound_props; COMBAT.md 7.2 / 7.5): native prefabs on a bone of the hero's
    /// agent, through MBAgentVisuals.AddPrefabToAgentVisualBoneByBoneType (native's own way of putting a prop on a bone, as
    /// the popup scenes do). No skinning and no new asset:
    /// <list type="bullet">
    /// <item>a lost eye: a patch on the head (prop.eye_left / prop.eye_right);</item>
    /// <item>blind in both eyes: a band over the eyes (prop.blindfold), instead of the patches;</item>
    /// <item>a lost hand or arm: a hook on the wrist (prop.hook_left / prop.hook_right), and a lost leg: a peg below the
    /// knee (prop.peg_left / prop.peg_right) -- only while combat_wound_hand_visual scales the missing part away, so a
    /// hook never hangs beside a whole hand.</item>
    /// </list>
    /// Each prop is a line in ModuleData/cwe_combat_clips.txt: <c>prefab|bone|x,y,z|yaw,pitch,roll|size</c> (bone: a
    /// HumanBone name; the offset in metres in the bone's frame; the angles in degrees; size: the prop's longest side in
    /// metres -- the prefab's own bounding box is scaled to it). The stand-in prefabs are native's (hawk_strap,
    /// kitchen_hook, bd_wood_stick_a) until real meshes exist; the defaults want an eye check in the playtest.
    /// Attached once per agent, on the main thread, after the agent has settled (AgentLodGuard: 1.5 s after his build).
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool WoundPropsOn => BattleSettings.CombatWoundProps && LastingWounds.On;
        public int PropsAttached, PropsFailed;

        private static readonly (string Key, string Default)[] PropDefaults =
        {
            ("prop.eye_left", "hawk_strap|Head|-0.035,0.09,0.075|0,0,0|0.06"),
            ("prop.eye_right", "hawk_strap|Head|0.035,0.09,0.075|0,0,0|0.06"),
            ("prop.blindfold", "hawk_strap|Head|0,0.09,0.07|0,0,90|0.18"),
            ("prop.hook_left", "kitchen_hook|HandL|0,0,0|0,0,0|0.14"),
            ("prop.hook_right", "kitchen_hook|HandR|0,0,0|0,0,0|0.14"),
            ("prop.peg_left", "bd_wood_stick_a|CalfL|0,0,0|0,0,0|0.42"),
            ("prop.peg_right", "bd_wood_stick_a|CalfR|0,0,0|0,0,0|0.42"),
        };

        /// <summary>Step: a hero's agent, once, after he has settled.</summary>
        private void StepWoundProps(Agent a, State s)
        {
            if (s.PropsDone || !WoundPropsOn || _t - s.Born < 1.5f || !AgentLodGuard.Settled(a, 1.5f)) return;
            s.PropsDone = true;
            Hero h = HeroOf(a);
            if (h == null) return;
            Wound w = LastingWounds.Of(h);
            if (w == Wound.None) return;
            bool left = (w & Wound.LostLeftEye) != 0, right = (w & Wound.LostRightEye) != 0;
            if (left && right) Prop(a, "prop.blindfold");
            else if (left) Prop(a, "prop.eye_left");
            else if (right) Prop(a, "prop.eye_right");
            if (!CombatWounds_HandVisualOn) return;   // a hook or a peg only where the part is scaled away
            if ((w & (Wound.LostLeftHand | Wound.LostLeftArm)) != 0) Prop(a, "prop.hook_left");
            if ((w & (Wound.LostRightHand | Wound.LostRightArm)) != 0) Prop(a, "prop.hook_right");
            if ((w & Wound.LostLeftLeg) != 0) Prop(a, "prop.peg_left");
            if ((w & Wound.LostRightLeg) != 0) Prop(a, "prop.peg_right");
        }

        private static bool CombatWounds_HandVisualOn => BattleSettings.CombatWoundHandVisual;

        private void Prop(Agent a, string key)
        {
            string spec = null;
            foreach (var d in PropDefaults) if (d.Key == key) spec = ClipNames.Get(key, d.Default);
            if (string.IsNullOrEmpty(spec)) return;
            try
            {
                string[] f = spec.Split('|');
                if (f.Length < 5 || !Enum.TryParse(f[1].Trim(), out HumanBone bone)) { PropsFailed++; return; }
                MBAgentVisuals v = a.AgentVisuals;
                if (v == null) return;
                CompositeComponent c = v.AddPrefabToAgentVisualBoneByBoneType(f[0].Trim(), bone);
                if (c == null || !c.IsValid)
                {
                    if (PropsFailed++ < 5) Log.Info($"combat: wound prop {key} ({f[0]}) could not be put on {a.Name}");
                    return;
                }
                Vec3 at = Vec(f[2]), angles = Vec(f[3]);
                float size = Num(f[4], 0.1f);
                // The prefab's longest side, from its first mesh's bounding box, scaled to the wanted size.
                float scale = 1f;
                MetaMesh mesh = c.GetFirstMetaMesh();
                if (mesh != null)
                {
                    BoundingBox box = mesh.GetBoundingBox();
                    Vec3 ext = box.max - box.min;
                    float longest = Math.Max(ext.x, Math.Max(ext.y, ext.z));
                    if (longest > 0.001f) scale = size / longest;
                }
                MatrixFrame frame = MatrixFrame.Identity;
                frame.rotation.RotateAboutUp(angles.x * MathF.DegToRad);
                frame.rotation.RotateAboutSide(angles.y * MathF.DegToRad);
                frame.rotation.RotateAboutForward(angles.z * MathF.DegToRad);
                frame.rotation.ApplyScaleLocal(scale);
                frame.origin = at;
                c.Frame = frame;
                PropsAttached++;
                Log.Info($"combat: wound prop -- {a.Name}: {key} ({f[0]} on {bone}, scaled {scale:F3})");
            }
            catch (Exception e)
            {
                if (PropsFailed++ < 5) Log.Info($"combat: wound prop {key} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static Vec3 Vec(string s)
        {
            string[] p = s.Split(',');
            return new Vec3(p.Length > 0 ? Num(p[0], 0f) : 0f, p.Length > 1 ? Num(p[1], 0f) : 0f, p.Length > 2 ? Num(p[2], 0f) : 0f);
        }

        private static float Num(string s, float fallback) =>
            float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }
}
