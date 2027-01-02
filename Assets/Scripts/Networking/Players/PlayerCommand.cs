using AlliantTower;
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
        public static bool Restart => Keys.Down(Bind.ResetCity);

        public static PlayerCommand Read(uint sequence)
        {
            // One place for the mouse speed: everything that turns a view or an arm works from this
            var you = PlayerRegistry.LocalPlayer;
            bool driving = you && !you.Flying && (you.Now == Player.State.InCar || you.Now == Player.State.InMachine);
            float look = driving ? Keys.VehicleLook : Keys.FootLook;
            return new PlayerCommand
            {
                Sequence = sequence,
                Pointer = Input.mousePosition,
                Detonate = Keys.Down(Bind.Detonate),
                Lift = Keys.Axis(Bind.FlyUp, Bind.FlyDown),
                Move = new Vector2(Keys.Axis(Bind.Right, Bind.Left), Keys.Axis(Bind.Forward, Bind.Back)),
                LookDelta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * look,
                Run = Keys.Held(Bind.Boost),
                Jump = Keys.Down(Bind.Jump),
                Climb = Keys.Held(Bind.Jump),
                Tumble = Keys.Down(Bind.Tumble),
                Use = Keys.Down(Bind.Use),
                ToggleFly = Keys.Down(Bind.Fly),
                Holster = Keys.Down(Bind.Holster),
                Rockets = Keys.Down(Bind.Rockets),
                Charges = Keys.Down(Bind.Charges),
                Cycle = false,
                Fire = Keys.Down(Bind.Fire),
                FireHeld = Keys.Held(Bind.Fire),
                Zoom = Keys.Held(Bind.Zoom)
            };
        }
    }
}
