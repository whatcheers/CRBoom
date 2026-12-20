using System.Reflection;
using CedarRally;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod RocketJumpCheck.Run
public static class RocketJumpCheck
{
    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = Vector3.down * .5f;
        floor.transform.localScale = new Vector3(500, 1, 500);
        var actor = new GameObject("Test jumper");
        actor.layer = Player.Layer;
        var player = actor.AddComponent<Player>();
        var walk = actor.GetComponent<PlayerWalk>();
        var body = actor.GetComponent<CharacterController>();
        body.height = PlayerWalk.Height;
        body.radius = PlayerWalk.Radius;
        body.center = Vector3.up * (body.height / 2);
        body.minMoveDistance = 0;
        // Supply the movement dependencies without loading a humanoid rig.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PlayerWalk).GetField("player", flags).SetValue(walk, player);
        typeof(PlayerWalk).GetField("view", flags).SetValue(walk, actor.GetComponent<PlayerCamera>());
        typeof(PlayerWalk).GetField("body", flags).SetValue(walk, body);
        var tick = (System.Action<float>)typeof(PlayerWalk).GetMethod("Walk", flags).CreateDelegate(typeof(System.Action<float>), walk);
        var rocket = new GameObject("Test rocket").AddComponent<Rocket>();
        var ragdoll = actor.GetComponent<PlayerRagdoll>();
        typeof(PlayerRagdoll).GetField("walk", flags).SetValue(ragdoll, walk);
        typeof(PlayerRagdoll).GetField("player", flags).SetValue(ragdoll, player);
        void CheckDebris()
        {
            var chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chunk.transform.position = actor.transform.position + Vector3.up + Vector3.right * .9f;
            var rb = chunk.AddComponent<Rigidbody>();
            rb.mass = 80;
            rb.linearVelocity = Vector3.left * 20;
            Physics.SyncTransforms();
            Check(rb.GetPointVelocity(chunk.transform.position).x < -10, "moving debris fixture");
            typeof(PlayerRagdoll).GetMethod("LookForHits", flags).Invoke(ragdoll, null);
            Object.DestroyImmediate(chunk);
            Check(player.Now == Player.State.OnFoot, "debris interrupted boost");
        }
        Physics.SyncTransforms();

        void Check(bool ok, string message)
        {
            if (!ok) throw new System.Exception("RocketJumpCheck failed: " + message);
        }

        foreach (int hz in new[] { 30, 60, 144 })
        {
            float dt = 1f / hz;
            float Trial(float offset, bool space)
            {
                walk.Place(Vector3.up * .01f, Vector3.zero);
                Physics.SyncTransforms();
                for (int i = 0; i < 5; i++) tick(dt);
                Check(walk.Grounded, "initial grounding");
                walk.jump = space;
                var centre = Vector3.up * Rocket.StandOff + Vector3.right * offset;
                bool launched = walk.RocketJump(centre, rocket.radius, rocket.pushSpeed);
                tick(dt);
                if (offset > 20)
                {
                    Check(!launched && walk.Grounded && walk.Velocity == Vector3.zero, "distant blast");
                    return 0;
                }
                Check(launched && !walk.Grounded, "launch");
                float peak = actor.transform.position.y;
                for (int i = 1; i < 10 * hz && !walk.Grounded; ++i)
                {
                    tick(dt);
                    peak = Mathf.Max(peak, actor.transform.position.y);
                    if (offset > 0 && i == hz / 4) Check(walk.Velocity.x < -1, "sideways momentum");
                }
                Check(walk.Grounded && player.Now == Player.State.OnFoot, "landing");
                Debug.Log($"RocketJumpCheck {hz}Hz offset={offset} space={space} peak={peak:F2} x={actor.transform.position.x:F2}");
                return peak;
            }
            Trial(30, false);
            Check(!walk.RocketJumping, "distant blast grants no protection");
            Check(walk.RocketJump(Vector3.zero, rocket.radius, rocket.pushSpeed) && walk.RocketJumping, "queued boost");
            for (int i = 0; i < hz / 4; i++) tick(dt);
            var before = walk.Velocity;
            var wall = actor.transform.position + Vector3.right * 2;
            CheckDebris();
            Check(!walk.Grounded && walk.RocketJumping && walk.RocketJump(wall, rocket.radius, rocket.pushSpeed), "wall boost");
            CheckDebris();
            tick(dt);
            Check(walk.Velocity.x < before.x && walk.Velocity.y > before.y && walk.RocketJumping, "chain momentum");
            for (int i = 0; i < 15 * hz && !walk.Grounded; i++) tick(dt);
            Check(walk.Grounded && !walk.RocketJumping, "chain ends on landing");
            float normal = Trial(0, false);
            Check(normal > 2 && Trial(0, true) > normal + 1, "jump boost");
            Trial(1, true);
        }
        Debug.Log("RocketJumpCheck PASS");
    }
}
