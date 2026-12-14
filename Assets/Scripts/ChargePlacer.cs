using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>Left click sticks a charge on the building, F sets them off in the order placed. On foot it goes where the crosshair points. While flying, Space sets them off too, and R starts over.</summary>
    public class ChargePlacer : MonoBehaviour
    {
        public Camera cam;
        public StructureGraph structure;
        public Material chargeMaterial;
        public float secondsBetweenBlasts = .06f;

        FlyCamera fly;                                                            // switched off while walking or driving
        bool Flying => !fly || fly.enabled;
        static CedarRally.Player Walker => CedarRally.Player.Instance && CedarRally.Player.Instance.Now != CedarRally.Player.State.InCar ? CedarRally.Player.Instance : null;

        readonly List<Explosive> charges = new List<Explosive>();

        void Awake()
        {
            fly = cam.GetComponentInParent<FlyCamera>();
            QualitySettings.shadowDistance = 500f;
            Time.maximumDeltaTime = .1f;                                          // slow down instead of spiralling when physics gets heavy
        }

        void Update()
        {
            if (GameMenu.Open) return;
            charges.RemoveAll(c => !c);                                           // gone along with the debris it was stuck to
            if (Input.GetMouseButtonDown(0) && !Input.GetMouseButton(1) && CedarRally.Weapons.UsingCharges) Place();
            if ((Input.GetKeyDown(KeyCode.F) || Flying && Input.GetKeyDown(KeyCode.Space)) && charges.Count > 0)
            {
                StartCoroutine(Blast(charges.ToArray()));
                charges.Clear();
            }
            if (Flying && Input.GetKeyDown(KeyCode.R)) SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        void Place()
        {
            Ray aim = cam.ScreenPointToRay(Input.mousePosition);
            if (!Flying && Walker)
            {
                if (!Walker.Aiming) return;
                aim = cam.ViewportPointToRay(new Vector3(.5f, .5f));
                aim.origin += aim.direction * Walker.GetComponent<CedarRally.PlayerCamera>().Reach;
            }
            if (!Physics.Raycast(aim, out var hit, 1500f)) return;
            if (hit.collider.TryGetComponent(out Piece piece)) { if (piece.Structure) structure = piece.Structure; }
            else if (!hit.collider.GetComponent<BreakableBuilding>() && !hit.collider.GetComponent<Skywalk>()) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(go.GetComponent<Collider>());
            go.name = "Charge";
            go.GetComponent<MeshRenderer>().sharedMaterial = chargeMaterial;
            go.transform.SetPositionAndRotation(hit.point + hit.normal * .2f, Quaternion.LookRotation(hit.normal));
            go.transform.localScale = new Vector3(.9f, .9f, .4f);
            go.transform.SetParent(hit.transform, true);                          // rides along if its piece comes loose
            var charge = go.AddComponent<Explosive>();
            charges.Add(charge);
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

        void OnGUI()
        {
            int debris = DebrisManager.Instance ? DebrisManager.Instance.Count : 0;
            GameMenu.ScaleGUI();
            GUI.Box(new Rect(10, 10, 500, 88), GUIContent.none);
            GUI.Label(new Rect(20, 16, 485, 80),
                $"Left click: {(CedarRally.Weapons.UsingCharges ? "place charge     F: detonate" : "fire rocket")}     1/2: weapon     Tab: fly / back     Esc: menu\n" +
                (!Flying ? Walker ? "WASD: walk     Shift: run     Space: jump     E: get in a car     Right mouse: aim\n\n"
                                  : "WASD: drive     Space: brake     Shift: handbrake     R: flip     E: get out\n\n"
                         : "Hold right mouse: look     WASD, Q/E: fly     Shift: fast     R: restart city\n\n") +
                $"{CedarRally.Weapons.Label}     Charges {charges.Count}     Standing {structure.Standing}/{structure.pieces.Length}     Debris {debris}");
        }
    }
}
