using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public sealed class SummitGun : MonoBehaviour
    {
        public Vector3 Entry => transform.TransformPoint(0, .1f, -3.8f);
        public bool InReach => Campaign.GunOpen && Vector3.Distance(player.Position, transform.position) < 5.2f;
        public bool Zoomed { get; set; }
        public float Elevation { get; private set; }
        public Vector3 Impact { get; private set; }
        public float Range => Vector3.Distance(Impact, transform.position);
        public float Remaining => Mathf.Max(0, readyAt - Time.time);
        public bool Ready => Remaining == 0;
        public bool HasTarget => Impact.y >= -100 && Campaign.GunAllows(Impact);

        Player player;
        Camera lens;
        Transform yaw, pitch, recoil, muzzle;
        Vector3 Eye => pitch.position - yaw.right * .85f + Vector3.up * .55f;
        Quaternion sight;
        float refreshAt;
        bool previousMSAA;
        readonly SummitPanorama panorama = new();
        void OnDestroy() => panorama.Release();
        readonly System.Collections.Generic.List<MeshRenderer> distantTrim = new();
        bool trimHidden;

        void SetTrim(bool hide)
        {
            if (trimHidden == hide) return;
            trimHidden = hide;
            foreach (var r in distantTrim)
                if (r) r.forceRenderingOff = hide;
        }
        float traverse, normalFov, readyAt, kick;
        AudioClip launch;
        bool Mounted => player.Now == Player.State.Artillery;

        public static SummitGun Install(Player owner)
        {
            var gun = new GameObject("Mt. Trashmore Howitzer").AddComponent<SummitGun>();
            gun.player = owner;
            gun.lens = owner.fly.GetComponentInChildren<Camera>();
            gun.launch = GameAudio.Clip("rocket-launch");
            // The original map pin sits on the hillside. Sample ground meshes only, excluding roofs and trees.
            var summit = new Vector3(1390, -200, -1380);
            // The crest is south of the old pin. Include the far side of the ridge.
            for (int x = 1360; x <= 1660; x += 8)
            for (int z = -1900; z <= -1450; z += 8)
            {
                var probe = new Vector3(x, 200, z);
                foreach (var h in Physics.RaycastAll(probe, Vector3.down, 400, Player.World, QueryTriggerInteraction.Ignore))
                {
                    if (h.point.y <= summit.y || h.normal.y < .97f) continue;
                    string n = h.collider.name;
                    if (n == "Grass" || n == "Ground base" || n == "Scrub" || n == "Roads" || n == "Far terrain")
                        summit = h.point;
                }
            }
            if (summit.y <= -200 && !Player.Ground(new Vector3(1390,200,-1380),400,out summit))
                summit = new Vector3(1390,0,-1380);
            summit.y += .35f; // Keep the concrete lip above the grass on uneven ground.
            Vector3 city = new Vector3(-20, 0, -25) - summit;
            city.y = 0;
            gun.transform.SetPositionAndRotation(summit, Quaternion.LookRotation(city));
            SummitGunModel.Create(gun.transform, out gun.yaw, out gun.pitch, out gun.recoil, out gun.muzzle);
            int index = System.Array.FindIndex(GameHUD.Landmarks, l => l.Name == "Mount Trashmore");
            GameHUD.Landmarks[index] = new GameHUD.Landmark("Mount Trashmore", "Southeast",
                gun.Entry.x, gun.Entry.z, gun.transform.eulerAngles.y);
            float flight = city.magnitude / SummitShell.Speed;
            gun.Aim(0, Mathf.Atan2(.5f * SummitShell.Gravity * flight * flight - summit.y - 2, city.magnitude) * Mathf.Rad2Deg);
            return gun;
        }

        public void Mount()
        {
            // The eye stays on the ridge. Cache tiny window/trim batches once per mount.
            distantTrim.Clear();
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                var r = b.details;
                if (!r || b.core || r.forceRenderingOff) continue;
                var bounds = r.bounds;
                if (bounds.SqrDistance(Eye) > 900 * 900 && bounds.size.y < 40)
                    distantTrim.Add(r);
            }
            previousMSAA = lens.allowMSAA;
            lens.allowMSAA = false;
            QualitySettings.shadowDistance = Mathf.Min(QualitySettings.shadowDistance, 125);
            normalFov = lens.fieldOfView;
            Aim(0, 0);
        }

        public void Dismount()
        {
            Zoomed = false;
            lens.fieldOfView = normalFov;
            QualitySettings.shadowDistance = GraphicsPreset.ShadowDistance;   // the preset may have changed meanwhile
            lens.allowMSAA = previousMSAA;
            panorama.Release();
            SetTrim(false);
        }

        static float Widest => Campaign.Active ? 115 : 90;                        // the old Clarion is round to the left

        public void Aim(float yawDelta, float elevationDelta)
        {
            traverse = Mathf.Clamp(traverse + yawDelta, -Widest, Widest);
            Elevation = Mathf.Clamp(Elevation + elevationDelta, -3, Campaign.Active ? 26 : 17);
            yaw.localRotation = Quaternion.Euler(0, traverse, 0);
            pitch.localRotation = Quaternion.Euler(-Elevation, 0, 0);
            Predict();
            sight = Quaternion.LookRotation(Impact - Eye);
        }

        void Predict()
        {
            Vector3 start = muzzle.position, velocity = pitch.forward * SummitShell.Speed;
            Vector3 at = start;
            for (int i = 1; i <= SummitShell.Steps; ++i)
                if (SummitShell.Advance(start, velocity, i, ref at)) break;
            Impact = at;
            refreshAt = Time.time + .25f;
        }

        public void Reload()
        {
            if (Mounted && !NetworkWeapons.Operate(this, true)) ReloadRemote();
        }

        internal Vector3 Angles => new Vector3(traverse, Elevation, 0);
        internal void SetAngles(Vector3 angles)
        {
            if (angles != Angles) Aim(angles.x - traverse, angles.y - Elevation);
        }
        internal void Sync(Vector3 angles, float remaining)
        {
            if (!Mounted) SetAngles(angles);
            readyAt = Time.time + remaining;
        }
        internal void ReloadRemote()
        {
            if (float.IsPositiveInfinity(readyAt)) readyAt = Time.time + 10;
        }

        public bool Fire()
        {
            if (!Mounted || !Ready || !HasTarget) return false;
            if (NetworkWeapons.Operate(this, false)) return true;
            return FireRemote();
        }

        internal bool FireRemote()
        {
            if (!Ready || !HasTarget) return false;
            SummitShell.Launch(muzzle.position, pitch.forward);
            Recoil();
            return true;
        }
        internal void Recoil()
        {
            readyAt = float.PositiveInfinity;
            kick = 1;
            if (GameAudio.Instance) GameAudio.Instance.Play(launch, muzzle.position, 1, .62f, 30);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.55f, muzzle.position);
        }

        void Update()
        {
            if (kick > 0)
            {
                kick = Mathf.MoveTowards(kick, 0, Time.deltaTime * 1.65f);
                recoil.localPosition = Vector3.back * (.76f * kick * kick);
            }
            if (!Mounted || !player.keyboard || GameMenu.Open || GameHUD.BlocksGameplay) return;
            Zoomed = Input.GetMouseButton(1);
            float sensitivity = Zoomed ? .08f : .45f;
            float dx = Input.GetAxisRaw("Mouse X"), dy = Input.GetAxisRaw("Mouse Y");
            if (dx != 0 || dy != 0) Aim(dx * sensitivity, dy * sensitivity * .22f);
            else if (Time.time >= refreshAt) Predict();
            if (Input.GetMouseButtonDown(0)) Fire();
            if (Input.GetKeyDown(KeyCode.R)) Reload();
        }

        void LateUpdate()
        {
            if (!Mounted) return;
            panorama.Show(lens, !Zoomed);
            SetTrim(!Zoomed);
            // A collapsing target can move the marker, but only the operator moves the sight.
            player.fly.transform.SetPositionAndRotation(Eye, sight);
            lens.fieldOfView = Mathf.MoveTowards(lens.fieldOfView, Zoomed ? 14 : 48, Time.deltaTime * 200);
        }
    }
}



