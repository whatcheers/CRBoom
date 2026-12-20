using System;
using System.Collections;
using System.Linq;
using AlliantTower;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    public sealed class NetworkTestHarness : MonoBehaviour
    {
        NetworkManager net;
        SessionManager session;
        bool lateJoinMode, stressMode;
        float nextStats, frameSum, frameMax;
        int frameCount;
        bool sawCar, sawCharge, sawRelease, client1Disconnected;
        int trackedCarId;
        ulong client1Id = ulong.MaxValue;

        public void Initialize(NetworkManager manager, SessionManager owner)
        {
            net = manager;
            session = owner;
            var args = Environment.GetCommandLineArgs();
            lateJoinMode = Array.IndexOf(args, "-crLateJoinExercise") >= 0;
            stressMode = Array.IndexOf(args, "-crStressExercise") >= 0;
            nextStats = Time.unscaledTime + 2f;
            if (net.IsServer && Array.IndexOf(args, "-crHeavyExercise") >= 0) StartCoroutine(HostHeavySequence());
            if (lateJoinMode && session.Epoch == 0)
            {
                if (net.IsServer)
                {
                    net.OnClientDisconnectCallback += OnPeerLeft;
                    StartCoroutine(HostLateJoinSequence());
                }
                else
                {
                    StartCoroutine(ClientLateJoinObserver());
                }
            }
        }

        void OnDestroy()
        {
            if (net) net.OnClientDisconnectCallback -= OnPeerLeft;
        }

        void OnPeerLeft(ulong id)
        {
            if (id == client1Id) client1Disconnected = true;
        }

        void Update()
        {
            if (!stressMode || !net || !net.IsListening) return;
            float ms = Time.unscaledDeltaTime * 1000f;
            frameSum += ms;
            if (ms > frameMax) frameMax = ms;
            frameCount++;
            if (Time.unscaledTime < nextStats) return;
            nextStats = Time.unscaledTime + 2f;
            float avg = frameCount > 0 ? frameSum / frameCount : 0f;
            float carErr = NetworkVehicle.Instance ? NetworkVehicle.Instance.LastPredictionError : 0f;
            string role = net.IsServer ? "host" : "client";
            Debug.Log($"CRNET stats role={role} players={PlayerRegistry.PlayersById.Count} avgMs={avg:F1} maxMs={frameMax:F1} worldCount={StructuralReplication.WorldCount} worldRev={StructuralReplication.WorldRevision} carErr={carErr:F3}");
            frameSum = 0f;
            frameMax = 0f;
            frameCount = 0;
        }

        // A Summit strike downtown, so the next player to join needs a really large snapshot.
        IEnumerator HostHeavySequence()
        {
            while (net.ConnectedClientsIds.Count < 2 || !Player.Instance || !CityLifeManager.Instance || !CityLifeManager.Instance.Ready)
                yield return null;
            yield return new WaitForSecondsRealtime(3f);
            var origin = Player.Instance.Position;
            var building = FindAnyObjectByType<NetworkBootstrap>().buildings
                .Where(b => b && b.isActiveAndEnabled && b.GetComponent<MeshFilter>())
                .OrderBy(b => b.GetComponent<Renderer>().bounds.SqrDistance(origin)).First();
            SummitBlast.Detonate(building.GetComponent<Renderer>().bounds.center);
            yield return new WaitForSecondsRealtime(30f);
            Debug.Log($"CRNET heavy stage=ready revision={StructuralReplication.WorldRevision} count={StructuralReplication.WorldCount}");
        }

        // Clicks a distant facade from the chase camera while driving, and checks the charge lands there.
        IEnumerator CarCharge()
        {
            yield return new WaitForSecondsRealtime(.3f);
            var from = Player.Instance.fly.transform.position;
            for (int i = 0; i < 360; i += 3)
            {
                var ray = new Ray(from, Quaternion.Euler(-8, i, 0) * Vector3.forward);
                if (!Physics.Raycast(ray, out var hit, 200f) || hit.distance < 15 || !hit.collider.GetComponent<BreakableBuilding>()) continue;
                ChargePlacer.Instance.Place(ray, Player.Instance.Charges, Player.Instance);
                float until = Time.realtimeSinceStartup + 5;
                while (Time.realtimeSinceStartup < until)
                {
                    if (NetworkWeapons.OwnChargeNear(hit.point, .5f)) { Debug.Log("CRNET latejoin car_charge=ok"); yield break; }
                    yield return null;
                }
                Debug.LogError($"CRNET latejoin car_charge=missed aimed={hit.point}");
                yield break;
            }
            Debug.LogError("CRNET latejoin car_charge=no facade in view");
        }

        IEnumerator HostLateJoinSequence()
        {
            while (net.ConnectedClientsIds.Count < 2 || !Player.Instance || !CityLifeManager.Instance || !CityLifeManager.Instance.Ready || !ChargePlacer.Instance)
                yield return null;

            client1Id = net.ConnectedClientsIds.Where(id => id != NetworkManager.ServerClientId).Min();
            Player client1 = null;
            while (!(client1 = PlayerRegistry.LookupPlayer(client1Id))) yield return null;

            yield return new WaitForSecondsRealtime(1f);

            // 1. Break nearest building and one non-column piece.
            var map = FindAnyObjectByType<NetworkBootstrap>();
            var origin = Player.Instance.Position;
            var building = map.buildings
                .Where(b => b && b.isActiveAndEnabled && b.GetComponent<MeshFilter>() && b.GetComponent<MeshCollider>())
                .OrderBy(b => b.GetComponent<Renderer>().bounds.SqrDistance(origin))
                .First();
            var point = building.GetComponent<MeshCollider>().ClosestPointOnBounds(origin);
            building.Hit(point, 6f, 5000f, 12f);
            float waitUntil = Time.realtimeSinceStartup + 20f;
            while (!building.Ready && Time.realtimeSinceStartup < waitUntil) yield return null;
            if (building.Ready)
            {
                foreach (var p in building.Graph.pieces)
                {
                    if (p && !p.IsBroken && p.kind != PieceKind.Column)
                    {
                        p.Break(Vector3.up * 4f);
                        Debug.Log($"CRNET latejoin broke piece={p.NetworkKey}");
                        break;
                    }
                }
            }

            // 2. Break at least one nearby CityLifeManager prop.
            int cityBroken = CityLifeManager.Instance.BreakNearestProp(origin, 250f, out var propPos) ? 1 : 0;
            Debug.Log($"CRNET latejoin cityBroken={cityBroken} pos={propPos}");

            // 3. Place an armed sticky charge owned by client-1.
            var bounds = building.GetComponent<Renderer>().bounds;
            var from = bounds.center + Vector3.up * 2f + (origin - bounds.center).normalized * (bounds.extents.magnitude + 15f);
            var to = bounds.center;
            ChargePlacer.Instance.Place(new Ray(from, (to - from).normalized), client1.Charges, client1);
            int chargeCount = client1.Charges.Count;

            // 4. Seat client-1 in an unoccupied RallyCar.
            RallyCar seatedCar = null;
            foreach (var car in FindObjectsByType<RallyCar>().OrderBy(c => c.name, StringComparer.Ordinal))
            {
                if (car.occupied) continue;
                var door = car.transform.position + car.transform.rotation * new Vector3(-2.2f, 1f, 0f);
                if (!Player.Ground(door, 4f, out var feet)) feet = car.transform.position + Vector3.right * 2f;
                client1.GetComponent<PlayerWalk>().Place(feet + Vector3.up * 0.05f, Vector3.zero, feet);
                client1.SetSeat(car);
                seatedCar = car;
                trackedCarId = NetworkVehicle.Id(car);
                break;
            }

            yield return new WaitForSecondsRealtime(0.5f);
            Debug.Log($"CRNET latejoin stage=ready revision={StructuralReplication.WorldRevision} count={StructuralReplication.WorldCount} cityBroken={cityBroken} car={trackedCarId} charge={chargeCount}");

            // Wait for PowerShell harness to kill client-1 after client-2 verifies late-join state.
            while (!client1Disconnected) yield return null;
            yield return new WaitForSecondsRealtime(1.2f);
            bool occupied = seatedCar && seatedCar.occupied;
            int remainingCharges = NetworkWeapons.ActiveChargeCount;
            Debug.Log($"CRNET latejoin cleanup=ok car={trackedCarId} occupied={occupied} charges={remainingCharges}");

            // Trigger authoritative city restart for host + client-2.
            yield return new WaitForSecondsRealtime(0.5f);
            session.TriggerRestart();
        }

        IEnumerator ClientLateJoinObserver()
        {
            while (!net.IsConnectedClient || !NetworkVehicle.Instance) yield return null;
            bool shot = false;
            while (true)
            {
                if (!shot && Player.Instance && Player.Instance.Car && ChargePlacer.Instance)
                {
                    shot = true;
                    StartCoroutine(CarCharge());
                }
                if (!sawCar)
                {
                    foreach (var p in PlayerRegistry.ConnectedPlayers)
                    {
                        if (p && p.PlayerId == 1 && p.Car)
                        {
                            trackedCarId = NetworkVehicle.Id(p.Car);
                            sawCar = true;
                            Debug.Log($"CRNET latejoin client saw_car={trackedCarId} driver=1");
                            break;
                        }
                    }
                }
                else if (!sawRelease)
                {
                    var car = NetworkVehicle.Find(trackedCarId);
                    if (car && !car.occupied)
                    {
                        sawRelease = true;
                        Debug.Log($"CRNET latejoin client saw_release={trackedCarId}");
                    }
                }
                if (!sawCharge && NetworkWeapons.ActiveChargeCount > 0)
                {
                    sawCharge = true;
                    Debug.Log($"CRNET latejoin client saw_charge={NetworkWeapons.ActiveChargeCount}");
                }
                yield return new WaitForSecondsRealtime(0.2f);
            }
        }
    }
}
