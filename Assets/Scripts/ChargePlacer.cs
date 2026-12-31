using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using CedarRally;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>Left click sticks a charge on the building, F sets them off in the order placed. On foot and in a car it goes where the crosshair points. It sticks to anything solid: buildings, vehicles, roads. While flying, Space sets them off too, and R starts over in single player.</summary>
    [DefaultExecutionOrder(70)] // Read weapon selection after Weapons.Update.
    public class ChargePlacer : MonoBehaviour
    {
        public static ChargePlacer Instance { get; private set; }
        public Camera cam;
        public StructureGraph structure;
        public float secondsBetweenBlasts = .06f;

        public int ArmedCount => SessionManager.IsReplica ? NetworkWeapons.LocalCharges : Player.Instance ? Player.Instance.Charges.Count : standalone.Count;

        FlyCamera fly;                                                            // switched off while walking or driving
        bool Flying => !fly || fly.enabled;
        readonly List<Explosive> standalone = new();

        void Awake()
        {
            Instance = this;
            fly = cam.GetComponentInParent<FlyCamera>();
            Time.maximumDeltaTime = .1f;                                          // slow down instead of spiralling when physics gets heavy
        }

        void Update()
        {
            bool blocked = GameMenu.Open || GameHUD.BlocksGameplay;
            if (!Player.Instance && !blocked)
                Process(null, LocalPlayerInput.Read(0), standalone);
            foreach (var owner in PlayerRegistry.ConnectedPlayers)
            {
                if (!owner || !owner.IsLocal || blocked) continue;
                Process(owner, owner.Command, owner.Charges);
            }
            if (!SessionManager.Online && !Match.Active && !Campaign.Active && !blocked && Flying && LocalPlayerInput.Restart)
                SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        void Process(Player owner, PlayerCommand command, List<Explosive> charges)
        {
            charges.RemoveAll(c => !c);
            if (owner && (owner.Now == Player.State.Artillery || owner.Now == Player.State.InMachine || owner.Now == Player.State.Splatted || !owner.Loadout || owner.Loadout.IsHolstered)) return;
            if (!Campaign.Owns(Weapon.Charges)) return;
            bool flying = owner ? owner.Flying : Flying;
            if (command.Fire && !command.Zoom && (!owner || owner.Loadout.Now == Weapon.Charges))
            {
                if (owner && owner.Aiming && !owner.Climbing)
                {
                    var view = owner.GetComponent<PlayerCamera>();
                    Place(new Ray(view.Eye + view.Look * view.Reach, view.Look), charges, owner);
                }
                else if (owner && owner.IsLocal && !flying && owner.Now == Player.State.InCar)
                    Place(cam.ViewportPointToRay(new Vector3(.5f, .5f)), charges, owner);
                else if ((!owner || owner.IsLocal) && flying)
                    Place(cam.ScreenPointToRay(command.Pointer), charges, owner);
            }
            if ((command.Detonate || flying && command.Jump) && !NetworkWeapons.Detonate()) Trigger(charges);
        }

        internal void Trigger(List<Explosive> charges)
        {
            if (charges.Count > 0)
            {
                PlantBlast.Watch(charges, charges.Count * secondsBetweenBlasts);
                StartCoroutine(Blast(charges.ToArray()));
                charges.Clear();
            }
        }

        internal void Place(Ray aim, List<Explosive> charges, Player owner)
        {
            if (NetworkWeapons.Request(false, aim)) return;
            if (!Aimed(aim, owner, out var hit)) return;
            if (hit.collider.TryGetComponent(out Piece piece) && piece.Structure) structure = piece.Structure;
            var go = Body(hit.point + hit.normal * .2f, Facing(hit.normal, aim.direction));
            // Rides along if its piece comes loose. The box of a parked car is only lent to it, so there it waits for the car to be thrown.
            if (!Lent(hit.collider)) go.transform.SetParent(hit.transform, true);
            var charge = go.AddComponent<Explosive>();
            charge.By = owner;
            charge.Loose = Lent(hit.collider);
            charges.Add(charge);
            PlantBlast.Ready(charges);
            NetworkWeapons.TrackShot(go.transform, owner, true);
            foreach (var near in Physics.OverlapSphere(go.transform.position, charge.radius))
                if (near.TryGetComponent(out BreakableBuilding building)) building.Prepare();   // so it is split by the time Space is pressed
        }

        static GameObject model;
        static Material paint;                                                    // one for all of them, so they blink together

        /// <summary>The C4 as it looks: .9 x .9 x .4 m, its back at z = -.2 and no collider.</summary>
        internal static GameObject Body(Vector3 at, Quaternion turned)
        {
            if (!model) model = Resources.Load<GameObject>("Weapons/Charge");
            var go = Instantiate(model, at, turned);
            go.name = "Charge";
            var r = go.GetComponent<MeshRenderer>();
            if (!paint) paint = new Material(r.sharedMaterial);
            r.sharedMaterial = paint;
            return go;
        }

        // Upright on a wall. On a road or a roof the lettering reads from where he stands.
        static Quaternion Facing(Vector3 normal, Vector3 look) => Quaternion.LookRotation(normal, Mathf.Abs(normal.y) > .8f ? look * Mathf.Sign(normal.y) : Vector3.up);

        // The lamp and the clock flash about once a second
        void LateUpdate()
        {
            if (paint) paint.SetColor(Glow, Color.white * (Mathf.Repeat(Time.time, .9f) < .45f ? 1.8f : .7f));
        }
        static readonly int Glow = Shader.PropertyToID("_EmissionColor");

        const float OwnCar = 35;                                                  // degrees down from which he means the car he sits in
        static readonly RaycastHit[] hits = new RaycastHit[256];

        static bool Lent(Collider c) => c.transform.parent && (c.name == "ParkedCarCol" || c.name == "Pack3Col");

        // The first solid thing in sight that a charge can stick to. CamBot shakes them off.
        static bool Aimed(Ray aim, Player owner, out RaycastHit best)
        {
            best = default;
            var own = owner && owner.Now == Player.State.InCar && aim.direction.y > -Mathf.Sin(OwnCar * Mathf.Deg2Rad) ? owner.Car : null;
            int count = Physics.RaycastNonAlloc(aim, hits, 1500f, Player.World, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var h = hits[i];
                if (h.distance >= nearest || own && h.collider.transform.IsChildOf(own.transform)) continue;
                nearest = h.distance;
                best = h;
            }
            var c = best.collider;
            return c && !c.GetComponentInParent<CamBotRig>() && !c.GetComponentInParent<PlayableArea>();
        }

        IEnumerator Blast(Explosive[] set)
        {
            foreach (var e in set)
            {
                if (!e) continue;
                e.Detonate();
                yield return new WaitForSeconds(secondsBetweenBlasts);
            }
        }
    }
}
