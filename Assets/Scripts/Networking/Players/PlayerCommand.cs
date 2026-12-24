using UnityEngine;

namespace CedarRally
{
    public struct PlayerCommand
    {
        public uint Sequence;
        public Vector2 Move, LookDelta;
        public bool Run, Jump, Climb, Tumble, Use, ToggleFly;
        public bool Holster, Rockets, Charges, Cycle, Fire, FireHeld, Zoom, Detonate;
        public float Lift;
        public Vector3 Pointer;

        public PlayerCommand Held() => new PlayerCommand
        {
            Sequence = Sequence, Move = Move, Run = Run, Climb = Climb, Zoom = Zoom, FireHeld = FireHeld,
            Lift = Lift, Pointer = Pointer
        };
    }

    // Consolidate input samples received between renders. Held values come from the
    // newest sample. A button press must survive a later release in the same frame.
    public sealed class PlayerCommandBuffer
    {
        PlayerCommand latest;
        bool initialized, pending;
        float received;

        public bool Push(PlayerCommand next, float now)
        {
            if (initialized && unchecked((int)(next.Sequence - latest.Sequence)) <= 0) return false;
            if (pending)
            {
                next.LookDelta += latest.LookDelta;
                next.Jump |= latest.Jump;
                next.Tumble |= latest.Tumble;
                next.Use |= latest.Use;
                next.ToggleFly |= latest.ToggleFly;
                next.Fire |= latest.Fire;
                next.Detonate |= latest.Detonate;
                if (!(next.Rockets || next.Charges || next.Cycle || next.Holster))
                {
                    next.Rockets = latest.Rockets;
                    next.Charges = latest.Charges;
                    next.Cycle = latest.Cycle;
                    next.Holster = latest.Holster;
                }
            }
            latest = next;
            received = now;
            initialized = pending = true;
            return true;
        }

        public PlayerCommand Take(float now)
        {
            PlayerCommand result = now - received > .3f ? new PlayerCommand { Sequence = latest.Sequence }
                : pending ? latest : latest.Held();
            pending = false;
            return result;
        }

        public void Clear()
        {
            latest = default;
            initialized = pending = false;
        }
    }

    internal static class LocalPlayerInput
    {
        public static bool Restart => Input.GetKeyDown(KeyCode.R);

        public static PlayerCommand Read(uint sequence)
        {
            float Key(KeyCode key) => Input.GetKey(key) ? 1 : 0;
            return new PlayerCommand
            {
                Sequence = sequence,
                Pointer = Input.mousePosition,
                Detonate = Input.GetKeyDown(KeyCode.F),
                Lift = Key(KeyCode.E) - Key(KeyCode.Q),
                Move = new Vector2(Key(KeyCode.D) - Key(KeyCode.A), Key(KeyCode.W) - Key(KeyCode.S)),
                LookDelta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")),
                Run = Input.GetKey(KeyCode.LeftShift),
                Jump = Input.GetKeyDown(KeyCode.Space),
                Climb = Input.GetKey(KeyCode.Space),
                Tumble = Input.GetKeyDown(KeyCode.T),
                Use = Input.GetKeyDown(KeyCode.E),
                ToggleFly = Input.GetKeyDown(KeyCode.Tab),
                Holster = Input.GetKeyDown(KeyCode.Alpha3),
                Rockets = Input.GetKeyDown(KeyCode.Alpha1),
                Charges = Input.GetKeyDown(KeyCode.Alpha2),
                Cycle = Input.mouseScrollDelta.y != 0,
                Fire = Input.GetMouseButtonDown(0),
                FireHeld = Input.GetMouseButton(0),
                Zoom = Input.GetMouseButton(1)
            };
        }
    }
}
