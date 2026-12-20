namespace CedarRally
{
    // Processed controls for one solver tick. Gear -1 holds the current gear, 0 selects neutral.
    public struct VehicleCommand
    {
        public uint Sequence, Tick;
        public float Steering, Throttle, Brake, Clutch, Handbrake, ShiftCooldown;
        public int Gear;
        public bool ShiftUp, ShiftDown, Reverse, Recover;
    }

    public partial class RallyCar
    {
        int requestedGear = -1;
        bool recover;
        uint simulationTick;
        public VehicleCommand LastCommand { get; private set; }
        internal int GearCount => drivetrain.GearCount;

        // Set only for a remote driver. The provider owns validation and input buffering.
        public System.Func<uint, VehicleCommand> CommandSource { get; set; }
        internal bool Replica { get; set; }
        internal System.Func<uint, VehicleCommand> ScriptedInput { get; set; }

        VehicleCommand ReadCommand()
        {
            if (occupied && ScriptedInput != null)
            {
                var input = ScriptedInput(simulationTick);
                input.Sequence = input.Tick = simulationTick;
                return input;
            }
            if (occupied && !playerControl && CommandSource != null)
                return CommandSource(simulationTick);

            // Keyboard, wheel and verifier scripts all feed the existing control fields.
            var command = new VehicleCommand
            {
                Tick = simulationTick, Sequence = simulationTick,
                Steering = steer, Throttle = throttle, Brake = brake,
                Handbrake = handbrake, Clutch = clutch, Reverse = reverse,
                ShiftUp = occupied && shiftUp, ShiftDown = occupied && shiftDown,
                ShiftCooldown = shiftCooldownTimer,
                Gear = occupied ? requestedGear : -1, Recover = occupied && recover
            };
            requestedGear = -1;
            recover = false;
            return command;
        }

        void ApplyCommand(in VehicleCommand command)
        {
            LastCommand = command;
            steer = command.Steering;
            throttle = command.Throttle;
            brake = command.Brake;
            handbrake = command.Handbrake;
            clutch = command.Clutch;
            reverse = command.Reverse;
            shiftUp = command.ShiftUp;
            shiftDown = command.ShiftDown;
            shiftCooldownTimer = command.ShiftCooldown;
            if (command.Gear >= 0) drivetrain.SelectGear(command.Gear);
            if (command.Recover) RecoverCar();
        }
    }
}
