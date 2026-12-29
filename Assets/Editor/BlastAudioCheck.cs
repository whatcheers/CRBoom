using System;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    public static class BlastAudioCheck
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run in batchmode only.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Vector3 origin = Vector3.zero, listener = Vector3.forward * 30;
            var echoes = new BlastPaths.Echo[3];
            var wall = new GameObject("Brick").AddComponent<BoxCollider>();
            wall.size = new Vector3(1, 40, 80);
            wall.transform.position = new Vector3(20.5f, 0, 15);
            Physics.SyncTransforms();

            // Mirroring across x=20 gives a 40-30-50 triangle.
            float wet = BlastPaths.Trace(origin, listener, echoes, out int count, out float blocked);
            Require(count == 1 && wet > 0, "Default trace lost nonbuilding reflections");
            wet = BlastPaths.Trace(origin, listener, echoes, out count, out blocked, buildingsOnly: true);
            Require(count == 0 && wet == 0, "Standalone prop reflected the blast");

            var floor = new GameObject("Floor").AddComponent<FloorMesh>();
            wall.transform.SetParent(floor.transform);
            wall.gameObject.AddComponent<Piece>().kind = PieceKind.Facade;
            Physics.SyncTransforms();
            wet = BlastPaths.Trace(origin, listener, echoes, out count, out blocked, buildingsOnly: true);
            Require(count == 1 && wet > 0 && blocked == 0, $"Side wall count={count} wet={wet} obstruction={blocked}");
            var echo = echoes[0];
            Require(Vector3.Distance(echo.point, new Vector3(20, 0, 15)) < .1f, $"Unexpected direction {echo.point}");
            float delayMs = (echo.distance - 30) * 1000 / 343;
            Require(Mathf.Abs(delayMs - 58.31f) < .1f, $"Unexpected delay {delayMs} ms");
            Debug.Log($"BlastAudioCheck point={echo.point} delay={delayMs:F2}ms wet={wet:F3}");

            wall.transform.SetPositionAndRotation(Vector3.forward * 15, Quaternion.Euler(0, 90, 0));
            Physics.SyncTransforms();
            BlastPaths.Trace(origin, listener, echoes, out count, out blocked, buildingsOnly: true);
            Require(blocked > 0, "Wall failed to obstruct direct sound");
            Debug.Log($"BlastAudioCheck obstruction={blocked}");

            wall.transform.SetParent(null);
            UnityEngine.Object.DestroyImmediate(floor.gameObject);
            Physics.SyncTransforms();
            wet = BlastPaths.Trace(origin, listener, echoes, out count, out blocked, buildingsOnly: true);
            Require(count == 0 && wet == 0 && blocked > 0, "Loose piece should only obstruct sound");

            UnityEngine.Object.DestroyImmediate(wall.gameObject);
            Physics.SyncTransforms();
            wet = BlastPaths.Trace(origin, listener, echoes, out count, out blocked, buildingsOnly: true);
            Require(count == 0 && wet == 0 && blocked == 0, "Removed wall still affects sound");
            var profile = Resources.Load<TextAsset>("Sounds/BlastEnvelope");
            Require(profile && profile.bytes.Length == 18 * 480 * 2, "Missing blast profile");
            Debug.Log("BlastAudioCheck PASS");
        }
    }
}
