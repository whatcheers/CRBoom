using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public enum Weapon { Rockets, Charges }

    /// <summary>
    /// What the player fights buildings with. It adds itself to the player, so no scene needs it.
    /// 1, 2 or the mouse wheel switch. Rockets work on foot and from the flying camera; ChargePlacer looks after the charges.
    /// </summary>
    [DefaultExecutionOrder(60)]                                                   // after the camera has moved
    public class Weapons : MonoBehaviour
    {
        public static Weapons Instance => Player.Instance ? Player.Instance.Loadout : null;
        static readonly string[] Names = { "Rocket launcher", "Charges" };

        public float reloadSeconds = 0.6f;

        Weapon selected = Weapon.Charges; // Leave the arms free until the launcher is selected.
        /// <summary>The weapon in use. Someone in a car can only use charges.</summary>
        public Weapon Now => player.Now == Player.State.InCar && !player.Flying ? Weapon.Charges : selected;
        bool holstered;
        public bool IsHolstered => (holstered && !player.Flying || !Campaign.Owns(selected)) && (player.Flying || player.Now != Player.State.InCar);
        public static bool Holstered => Instance && Instance.IsHolstered;
        public static bool UsingCharges => !Holstered && (!Instance || Instance.Now == Weapon.Charges);
        public static string Label => Holstered ? "Holstered" : Instance ? Names[(int)Instance.Now] : Names[1];
        public bool Loaded => Time.time >= ready || Campaign.Endless;
        const float EndlessReload = .25f;                                         // s between rockets that never run out
        public float ReloadProgress => Loaded ? 1f : Mathf.Clamp01(1f - (ready - Time.time) / Mathf.Max(reloadSeconds, 0.01f));
        public bool IsZoomed => view && view.Zoomed;
        public bool AimedDestructible { get; private set; }
        public string AimedTargetName { get; private set; }
        public StructureGraph AimedStructure { get; private set; }
        /// <summary>What the crosshair, or the mouse while flying, points at.</summary>
        public Vector3 Target { get; private set; }

        Player player;
        PlayerCamera view;
        LauncherPose launcher;
        Camera cam;
        Rocket rocket;
        AudioClip launch;
        float ready;
        bool fire;
        BreakableBuilding watched, solid;                                         // solid: what he points at, if it is a building still in one piece
        float watchedSince;
        Ray sight;                                                                // what Target was found along
        const float NetworkGrace = .15f;                                          // s a client's shot may arrive ahead of the host's reload timer
        const float SplitAfter = .25f;                                            // s of taking aim at a building before it is split, ready for the hit

        void Awake()
        {
            player = GetComponent<Player>();
            view = GetComponent<PlayerCamera>();
            if (player.IsLocal) cam = player.fly.GetComponentInChildren<Camera>();
            rocket = Resources.Load<Rocket>("Weapons/Rocket");
            launch = GameAudio.Clip("rocket-launch");
            launcher = gameObject.AddComponent<LauncherPose>();
            Target = transform.position + transform.forward * 50;
        }

        internal void RestoreSelection(Weapon weapon, bool stowed)
        {
            selected = weapon;
            holstered = stowed;
        }

        public void Select(Weapon weapon)
        {
            if (player.Climbing || player.IsLocal && !Campaign.Owns(weapon)) return;
            selected = weapon;
            holstered = false;
        }

        void Update()
        {
            if (player.Now == Player.State.Artillery || player.Now == Player.State.Splatted) return;
            var command = player.Command;
            view.Zoomed = false;
            if (player.Now == Player.State.InCar && !player.Flying) return;
            if (player.Aiming && !player.Climbing && command.Holster) holstered = !holstered;
            else if (command.Rockets) Select(Weapon.Rockets);
            else if (command.Charges) Select(Weapon.Charges);
            else if (command.Cycle) Select((Weapon)(1 - (int)selected));
            if (IsHolstered || player.Climbing || Now != Weapon.Rockets) return;
            fire = command.Fire || command.FireHeld && Campaign.Endless && player.IsLocal;
            view.Zoomed = player.Aiming && command.Zoom;
        }

        void LateUpdate()
        {
            bool onFoot = !player.Flying && player.Now == Player.State.OnFoot;
            launcher.Held = !IsHolstered && !player.Climbing && selected == Weapon.Rockets && player.Now != Player.State.InCar && player.Now != Player.State.Splatted;
            launcher.RocketIn = Loaded && !(Campaign.Active && player.IsLocal && !Campaign.Endless && Campaign.Rockets == 0);
            if (IsHolstered)
            {
                watched = solid = null;
                AimedDestructible = false;
                AimedTargetName = null;
                AimedStructure = null;
                fire = false;
                return;
            }
            if (onFoot || player.Flying) Aim(onFoot);
            if (fire && (player.IsLocal || player.Brain)) Fire();
            fire = false;
        }

        bool Aim(bool onFoot, Ray? requested = null)
        {
            Ray ray = requested.HasValue ? requested.Value : onFoot ? new Ray(view.Eye + view.Look * view.Reach, view.Look)   // where the view points, shaking aside
                             : cam ? cam.ScreenPointToRay(player.Command.Pointer) : new Ray(view.Eye, view.Look);
            sight = ray;
            bool found = Physics.Raycast(ray, out var hit, Rocket.Range, CamBotArmour.Shootable, QueryTriggerInteraction.Ignore);
            Target = found ? hit.point : ray.GetPoint(Rocket.Range);
            solid = null;
            AimedDestructible = false;
            AimedTargetName = null;
            AimedStructure = null;
            if (found)
            {
                if (hit.collider.TryGetComponent(out solid))
                {
                    AimedDestructible = true;
                    AimedTargetName = solid.name;
                    AimedStructure = solid.Graph;
                }
                else if (hit.collider.TryGetComponent(out Piece piece))
                {
                    AimedDestructible = true;
                    AimedStructure = piece.Structure;
                    AimedTargetName = piece.Structure ? piece.Structure.name.Replace(" (pieces)", "").Replace(" (breakable)", "") : piece.name;
                }
                else if (hit.collider.TryGetComponent(out Skywalk sky))
                {
                    AimedDestructible = true;
                    AimedTargetName = sky.name;
                }
            }
            var building = onFoot && view.Zoomed ? solid : null;
            if (building != watched) { watched = building; watchedSince = Time.time; }
            if (!SessionManager.IsReplica && watched && Time.time > watchedSince + SplitAfter) watched.Prepare();
            return found;
        }

        /// <summary>Sends a rocket at what the crosshair points at. Returns null if there is none to send, or if it went off at once.</summary>
        public Rocket Fire() => Fire(null);

        /// <param name="requested">A client's shot. It already waited for its own launcher to come up, and the host's copy can be a moment behind.</param>
        internal Rocket Fire(Ray? requested)
        {
            bool remote = requested.HasValue, onFoot = player.Aiming && (remote || launcher.Ready);
            if (IsHolstered || player.Climbing || Time.time < ready - (remote ? NetworkGrace : 0) || Now != Weapon.Rockets || !onFoot && !player.Flying) return null;
            if (!Campaign.Spend(player)) { ready = Time.time + .3f; return null; }
            ready = (remote ? Mathf.Max(Time.time, ready) : Time.time) + (Campaign.Endless && player.IsLocal ? EndlessReload : reloadSeconds);
            bool found = Aim(onFoot, requested);
            bool predicted = NetworkWeapons.Request(true, sight);
            if (!predicted && found)
                foreach (var near in Physics.OverlapSphere(Target, rocket.radius))
                    if (near.enabled && near.TryGetComponent(out BreakableBuilding building)) building.Prepare();   // so it is in pieces sooner

            Vector3 from = onFoot && !launcher.Ready ? view.Eye + sight.direction * .8f : onFoot ? launcher.Nose : view.Eye + view.Look * 1.5f - Vector3.up * .3f;
            // Target is the scenery behind. With a person under the crosshair the rocket has to head for him instead.
            bool aimingAtPlayer = Player.Struck(sight.origin, sight.direction, Vector3.Distance(sight.origin, Target), .1f, player, out float person, out _);
            Vector3 target = aimingAtPlayer ? sight.GetPoint(person) : Target;
            Vector3 way = (target - from).normalized, ray = (target - view.Eye).normalized;
            if (onFoot) launcher.Kick();
            BotBrain.Bang(from, player);
            if (GameAudio.Instance) GameAudio.Instance.Play(launch, from, .9f, Random.Range(1.08f, 1.16f), 25);
            if (player.IsLocal && CameraShake.Instance) CameraShake.Instance.Shake(.45f, from);
            if (onFoot && DustEmitter.Instance) DustEmitter.Instance.Backblast(launcher.Back, -launcher.Forward);

            // The tube can poke through a wall, or past what he points at: then it goes off right there
            if (predicted) return null;
            var shot = Instantiate(rocket, from - way * Rocket.Nose, Quaternion.LookRotation(way));
            shot.name = "Rocket";
            shot.Shooter = player;
            NetworkWeapons.TrackShot(shot.transform, player);
            if (onFoot) shot.Owner = GetComponent<PlayerWalk>();
            // Only bridge gaps in splitting trim while the arc still hugs the sight line.
            float distance = Vector3.Distance(from, Target);
            if (!aimingAtPlayer && solid && Rocket.Drop(distance / Rocket.Speed).magnitude <= Rocket.StandOff)
                shot.Fuse = distance;
            Vector3 chest = onFoot ? transform.position + Vector3.up * 1.4f : view.Eye;
            if (Physics.Linecast(chest, from, out var wall, CamBotArmour.Shootable, QueryTriggerInteraction.Ignore)) shot.Explode(wall.point + wall.normal * Rocket.StandOff);
            else if (Vector3.Dot(target - from, ray) < .1f) shot.Explode(target - ray * Rocket.StandOff);
            else return shot;
            return null;
        }
    }
}
