using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using CedarRally;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>Left click sticks a charge on the building, F sets them off in the order placed. On foot it goes where the crosshair points. While flying, Space sets them off too, and R starts over in single player.</summary>
    [DefaultExecutionOrder(70)] // Read weapon selection after Weapons.Update.
    public class ChargePlacer : MonoBehaviour
    {
        public static ChargePlacer Instance { get; private set; }
        public Camera cam;
        public StructureGraph structure;
        public Material chargeMaterial;
        public float secondsBetweenBlasts = .06f;

        public int ArmedCount => SessionManager.IsReplica ? NetworkWeapons.LocalCharges : Player.Instance ? Player.Instance.Charges.Count : standalone.Count;

        FlyCamera fly;                                                            // switched off while walking or driving
        bool Flying => !fly || fly.enabled;
        readonly List<Explosive> standalone = new();

        void Awake()
        {
            Instance = this;
            fly = cam.GetComponentInParent<FlyCamera>();
            QualitySettings.shadowDistance = 500f;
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
            if (!SessionManager.Online && !blocked && Flying && LocalPlayerInput.Restart)
                SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        void Process(Player owner, PlayerCommand command, List<Explosive> charges)
        {
            charges.RemoveAll(c => !c);
            if (owner && (owner.Now == Player.State.Artillery || owner.Now == Player.State.Splatted || !owner.Loadout || owner.Loadout.IsHolstered)) return;
            bool flying = owner ? owner.Flying : Flying;
            if (command.Fire && !command.Zoom && (!owner || owner.Loadout.Now == Weapon.Charges))
            {
                if (owner && owner.Aiming && !owner.Climbing)
                {
                    var view = owner.GetComponent<PlayerCamera>();
                    Place(new Ray(view.Eye + view.Look * view.Reach, view.Look), charges, owner);
                }
                else if ((!owner || owner.IsLocal) && (flying || owner && owner.Now == Player.State.InCar))
                    Place(cam.ScreenPointToRay(command.Pointer), charges, owner);
            }
            if ((command.Detonate || flying && command.Jump) && !NetworkWeapons.Detonate()) Trigger(charges);
        }

        internal void Trigger(List<Explosive> charges)
        {
            if (charges.Count > 0)
            {
                StartCoroutine(Blast(charges.ToArray()));
                charges.Clear();
            }
        }

        internal void Place(Ray aim, List<Explosive> charges, Player owner)
        {
            if (NetworkWeapons.Request(false, aim)) return;
            if (!Physics.Raycast(aim, out var hit, 1500f)) return;
            if (hit.collider.TryGetComponent(out Piece piece)) { if (piece.Structure) structure = piece.Structure; }
            else if (!hit.collider.GetComponent<BreakableBuilding>() && !hit.collider.GetComponent<Skywalk>() && !hit.collider.GetComponentInParent<RallyCar>()) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(go.GetComponent<Collider>());
            go.name = "Charge";
            go.GetComponent<MeshRenderer>().sharedMaterial = chargeMaterial;
            go.transform.SetPositionAndRotation(hit.point + hit.normal * .2f, Quaternion.LookRotation(hit.normal));
            go.transform.localScale = new Vector3(.9f, .9f, .4f);
            go.transform.SetParent(hit.transform, true);                          // rides along if its piece comes loose
            var charge = go.AddComponent<Explosive>();
            charges.Add(charge);
            NetworkWeapons.TrackShot(go.transform, owner, true);
            foreach (var near in Physics.OverlapSphere(go.transform.position, charge.radius))
                if (near.TryGetComponent(out BreakableBuilding building)) building.Prepare();   // so it is split by the time Space is pressed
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
