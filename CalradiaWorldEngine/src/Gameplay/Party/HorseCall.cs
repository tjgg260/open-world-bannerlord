using System;
using System.IO;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// R-153 horse_call (0; owner medieval-research lane; tools/design/HORSE_CALL.md): the rider whistles (horse_call_key, Q; pad LB+LT+D-pad up) and their
    /// horse answers and comes: on its own feet by the navmesh when it heard and the way is fair, cantering, then trotting, then walking
    /// to a spot beside them; out of range, with no way or stuck, it comes in from a spot the player cannot see (a move, or a spawn of the
    /// equipped horse when it is gone). Never a jump in view. The rules: <see cref="HorseCallRules"/> (xUnit HorseCallRulesTests).
    /// Idle it reads one key a frame; the switch is looked up about once a second, so a set: word works late (the Options key entry
    /// exists only when horse_call was on at start: then the raw key is read).
    /// </summary>
    internal sealed class HorseCall : MissionView
    {
        private const string VoiceEvent = "event:/Extra/voiceover";
        public static int Whistles, Answers, Arrivals, Brought, Spawned, GaveUp;

        private Agent _horse;              // the horse the player last rode (or the one brought)
        private bool _on;
        private int _checkIn;
        private float _t, _lastWhistle = -99f;

        // a call under way
        private bool _calling;
        private float _callStart, _answerAt = -1f, _reaimAt, _stuckSince, _stuckRef, _pace, _tryAt;
        private Vec2 _aimedAt;
        private Vec3 _spot;
        private bool _ownFeet;
        private string _why;

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            _t += dt;
            if (--_checkIn <= 0) { _checkIn = 60; _on = BattleSettings.HorseCall; }
            if (!_on) return;
            Agent me = Mission?.MainAgent;
            if (me == null || !me.IsActive()) return;
            if (me.MountAgent != null)
            {
                _horse = me.MountAgent;
                if (_calling) End("mounted", false);
                return;
            }
            if (_answerAt > 0f && _t >= _answerAt) { _answerAt = -1f; Neigh(_horse, "answers"); }
            if (KeyPressed()) Whistle(me);
            if (_calling) Tick(me);
        }

        private bool KeyPressed()
        {
            if (WorldMap.CweMapKeys.Find(WorldMap.CweMapKeys.HorseCall) != null) return WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.HorseCall, Input);
            return Enum.TryParse(BattleSettings.HorseCallKey, true, out InputKey k) && k != InputKey.Invalid && Input.IsKeyPressed(k);
        }

        private void Whistle(Agent me)
        {
            try
            {
                if (HorseCallRules.CoolingDown(_t, _lastWhistle)) return;
                if (Interiors.Interiors.IsInside || Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return;
                _lastWhistle = _t;
                Whistles++;
                PlayWhistle(me);
                Agent horse = _horse != null && _horse.IsActive() && _horse.RiderAgent == null ? _horse : null;
                if (_horse != null && _horse.IsActive() && _horse.RiderAgent != null && _horse.RiderAgent != me)
                {
                    Log.Info($"horse call: whistled; the horse is ridden by {_horse.RiderAgent.Name}");
                    return;
                }
                EquipmentElement mount = Hero.MainHero?.BattleEquipment?[EquipmentIndex.Horse] ?? EquipmentElement.Invalid;
                bool canBring = !mount.IsEmpty;
                Scene scene = Mission.Scene;
                float straight = float.NaN, pathLen = float.NaN;
                bool hasPath = false;
                if (horse != null)
                {
                    straight = horse.Position.AsVec2.Distance(me.Position.AsVec2);
                    if (straight <= BattleSettings.HorseCallRange)
                    {
                        WorldPosition from = horse.GetWorldPosition(), to = me.GetWorldPosition();
                        hasPath = scene.GetPathDistanceBetweenPositions(ref from, ref to, 0.6f, out pathLen);
                    }
                }
                HorseCallRules.Way way = HorseCallRules.Choose(horse != null, canBring, straight, BattleSettings.HorseCallRange, hasPath, pathLen);
                Log.Info($"horse call: whistled at ({me.Position.x:F0},{me.Position.y:F0}); horse {(horse != null ? $"{straight:F0} m off" : "gone")}, " +
                         $"path {(hasPath ? $"{pathLen:F0} m" : "none")}: {way}");
                if (way == HorseCallRules.Way.None) return;
                _calling = true;
                _callStart = _t;
                _ownFeet = way == HorseCallRules.Way.OwnFeet;
                _why = horse == null ? "gone" : !hasPath ? "no path" : straight > BattleSettings.HorseCallRange ? "out of range" : "a long way round";
                if (_ownFeet)
                {
                    _answerAt = _t + 0.6f + (horse.Index % 7) * 0.09f;
                    Answers++;
                    Aim(me, force: true);
                }
                else _tryAt = _t;
            }
            catch (Exception e) { Log.Info($"horse call: the whistle failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Tick(Agent me)
        {
            try
            {
                if (_t - _callStart > HorseCallRules.GiveUpSeconds) { End("gave up", true); return; }
                if (!_ownFeet)
                {
                    if (_t >= _tryAt) { _tryAt = _t + 1f; BringOutOfSight(me); }
                    return;
                }
                if (_horse == null || !_horse.IsActive() || _horse.RiderAgent != null) { End("the horse is gone", false); return; }
                if (_t >= _reaimAt) Aim(me, force: false);
                float d = _horse.Position.AsVec2.Distance(_spot.AsVec2);
                if (HorseCallRules.Arrived(d) || _horse.Position.AsVec2.Distance(me.Position.AsVec2) <= HorseCallRules.ArriveWithin)
                {
                    Arrivals++;
                    End($"arrived beside the player ({_horse.Position.AsVec2.Distance(me.Position.AsVec2):F1} m) after {_t - _callStart:F1} s", false);
                    Neigh(_horse, "stands");
                    return;
                }
                float pace = HorseCallRules.Pace(d);
                if (pace != _pace)
                {
                    _pace = pace;
                    _horse.SetMaximumSpeedLimit(pace, false);
                    Log.Info($"horse call: {d:F0} m to go, pace {pace:F1} m/s (moving at {_horse.GetCurrentVelocity().Length:F1})");
                }
                if (HorseCallRules.Stuck(_stuckRef, d, _t - _stuckSince))
                {
                    Log.Info($"horse call: no headway ({_stuckRef:F0} -> {d:F0} m in {_t - _stuckSince:F0} s): bringing it from out of sight");
                    _ownFeet = false;
                    _why = "stuck";
                    _tryAt = _t;
                    return;
                }
                if (_t - _stuckSince >= HorseCallRules.StuckSeconds) { _stuckSince = _t; _stuckRef = d; }
            }
            catch (Exception e) { Log.Info($"horse call: failed: {e.GetType().Name}: {e.Message}"); End("failed", false); }
        }

        /// <summary>The spot 2.5 m to the player's right, on the navmesh; the horse sent there (again when the player has moved).</summary>
        private void Aim(Agent me, bool force)
        {
            _reaimAt = _t + HorseCallRules.ReaimEvery;
            Vec2 here = me.Position.AsVec2;
            if (!force && (here - _aimedAt).Length < HorseCallRules.ReaimMoved) return;
            _aimedAt = here;
            Vec2 face = me.LookDirection.AsVec2;
            if (face.LengthSquared < 1e-4f) face = new Vec2(0f, 1f); else face = face.Normalized();
            HorseCallRules.RightOf(face.x, face.y, out float rx, out float ry);
            Scene scene = Mission.Scene;
            WorldPosition from = me.GetWorldPosition();
            _spot = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, here + new Vec2(rx, ry) * HorseCallRules.Beside);
            var wp = new WorldPosition(scene, _spot);
            _horse.SetScriptedPosition(ref wp, false);
            if (force)
            {
                _stuckSince = _t;
                _stuckRef = _horse.Position.AsVec2.Distance(_spot.AsVec2);
                _pace = 0f;
            }
        }

        /// <summary>Out of range, no way, stuck or gone: the first spot behind or beside the player that they cannot see (and, for a horse
        /// that is there, where it stands unseen too) takes it; then it comes on its own feet. Tried once a second.</summary>
        private void BringOutOfSight(Agent me)
        {
            PartyPresence pp = PartyPresence.Instance;
            if (pp == null) return;
            bool exists = _horse != null && _horse.IsActive() && _horse.RiderAgent == null;
            if (exists && !pp.Hidden(_horse.Position)) return;   // (it would vanish in view: wait until the player looks away)
            Scene scene = Mission.Scene;
            Vec2 here = me.Position.AsVec2;
            Vec2 face = me.LookDirection.AsVec2;
            if (face.LengthSquared < 1e-4f) face = new Vec2(0f, 1f); else face = face.Normalized();
            WorldPosition from = me.GetWorldPosition();
            for (int i = 0; i < HorseCallRules.HiddenSpots; i++)
            {
                if (!HorseCallRules.HiddenSpot(i, face.x, face.y, out float ox, out float oy)) break;
                Vec3 spot = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, here + new Vec2(ox, oy));
                if ((spot.AsVec2 - here).Length < 30f || !pp.Hidden(spot)) continue;
                Vec2 toMe = (here - spot.AsVec2).Normalized();
                if (exists)
                {
                    _horse.TeleportToPosition(spot);
                    Brought++;
                }
                else
                {
                    EquipmentElement mount = Hero.MainHero.BattleEquipment[EquipmentIndex.Horse];
                    EquipmentElement harness = Hero.MainHero.BattleEquipment[EquipmentIndex.HorseHarness];
                    Agent a = Mission.SpawnMonster(new ItemRosterElement(mount, 1), harness.IsEmpty ? default(ItemRosterElement) : new ItemRosterElement(harness, 1), in spot, in toMe);
                    if (a == null) { Log.Info("horse call: the horse could not be made"); return; }
                    _horse = a;
                    Spawned++;
                }
                Scouts.Instance?.AdoptPlayerHorse(_horse);
                Log.Info($"horse call: brought from out of sight ({_why}) to spot {i}, {(spot.AsVec2 - here).Length:F0} m off, unseen by the player");
                _ownFeet = true;
                _answerAt = _t + 0.4f;
                Answers++;
                Aim(me, force: true);
                return;
            }
        }

        private void End(string why, bool tell)
        {
            if (_horse != null && _horse.IsActive())
            {
                if (_horse.RiderAgent == null) _horse.DisableScriptedMovement();
                _horse.SetMaximumSpeedLimit(-1f, false);
            }
            if (tell)
            {
                GaveUp++;
                InformationManager.DisplayMessage(new InformationMessage("Your horse does not come."));
            }
            Log.Info($"horse call: {why}");
            _calling = false;
            _pace = 0f;
        }

        private void PlayWhistle(Agent me)
        {
            string path = System.IO.Path.Combine(ModulePaths.Own, "ModuleData", "Sounds", "cwe_horse_whistle.ogg");
            if (!File.Exists(path)) { Log.Info($"horse call: no whistle at {path}"); return; }
            SoundEvent se = SoundEvent.CreateEventFromExternalFile(VoiceEvent, path, Mission.Scene, true, false);
            if (se == null || !se.IsValid) return;
            se.SetEventMinMaxDistance(new Vec3(6f, 160f, 0f));
            se.SetPosition(me.GetEyeGlobalPosition());
            se.Play();
        }

        private void Neigh(Agent horse, string what)
        {
            if (horse == null || !horse.IsActive()) return;
            string name = $"event:/voice/combat/horse/0{horse.Index % 4 + 1}/neigh";
            SoundEvent e = SoundEvent.CreateEventFromString(name, Mission.Scene);
            if (e == null || !e.IsValid) { Log.Info($"horse call: no {name}"); return; }
            e.SetPosition(horse.Position + new Vec3(0f, 0f, 1.6f));
            e.Play();
            Log.Info($"horse call: the horse {what} ({name}, {horse.Position.AsVec2.Distance(Mission.MainAgent?.Position.AsVec2 ?? horse.Position.AsVec2):F0} m off)");
        }
    }
}
