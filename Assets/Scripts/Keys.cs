using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>Everything a player can put on another key. The names are written in the saved settings: do not rename them.</summary>
    public enum Bind
    {
        Forward, Back, Left, Right, Boost, Jump, Tumble, Use, Fire, Zoom, Rockets, Charges, Holster, Detonate, Reload,
        Accelerate, Reverse, SteerLeft, SteerRight, Brake, Handbrake, GearUp, GearDown, Neutral, CarView, LookLeft, LookRight, LookBack, RecoverCar,
        MachineForward, MachineBack, MachineLeft, MachineRight, ToolUp, ToolDown, TiltLeft, TiltRight, StickIn, StickOut, LookAround, Cab, RecoverMachine,
        Fly, FlyUp, FlyDown, ResetCity, Map, Help, Bot, NextSong, TimeOfDay, Hud
    }

    /// <summary>The player's keys and mouse speeds: what they are, and the saved copy of them. Ask here instead of Input.GetKey.</summary>
    public static class Keys
    {
        // Where a key works. Two actions may share a key when they never work in the same place
        [Flags] public enum In { Foot = 1, Car = 2, Machine = 4, Air = 8, All = 15 }

        public readonly struct Row
        {
            public readonly Bind id; public readonly int page; public readonly string name; public readonly In where; public readonly KeyCode first, second;
            public Row(Bind id, int page, string name, In where, KeyCode first, KeyCode second = KeyCode.None)
            { this.id = id; this.page = page; this.name = name; this.where = where; this.first = first; this.second = second; }
        }

        public static readonly string[] Pages = { "On foot", "In a car", "Machines", "Flying and more" };

        const In Walk = In.Foot | In.Air, Armed = In.Foot | In.Car | In.Air;
        public static readonly Row[] Rows =
        {
            new(Bind.Forward, 0, "Forward", Walk, KeyCode.W), new(Bind.Back, 0, "Back", Walk, KeyCode.S),
            new(Bind.Left, 0, "Left", Walk, KeyCode.A), new(Bind.Right, 0, "Right", Walk, KeyCode.D),
            new(Bind.Boost, 0, "Boost", Walk, KeyCode.LeftShift), new(Bind.Jump, 0, "Jump, climb, grab", In.Foot, KeyCode.Space),
            new(Bind.Tumble, 0, "Go limp", In.Foot, KeyCode.T), new(Bind.Use, 0, "Get in, get out, use", In.Foot | In.Car | In.Machine, KeyCode.E),
            new(Bind.Fire, 0, "Fire, plant", Armed, KeyCode.Mouse0), new(Bind.Zoom, 0, "Zoom", Walk, KeyCode.Mouse1),
            new(Bind.Rockets, 0, "Rockets", Armed, KeyCode.Alpha1), new(Bind.Charges, 0, "Charges", Armed, KeyCode.Alpha2),
            new(Bind.Holster, 0, "Holster", Armed, KeyCode.Alpha3), new(Bind.Detonate, 0, "Set off charges", Armed, KeyCode.F),
            new(Bind.Reload, 0, "Reload howitzer", In.Foot, KeyCode.R),

            new(Bind.Accelerate, 1, "Accelerate", In.Car, KeyCode.W, KeyCode.UpArrow), new(Bind.Reverse, 1, "Slow, reverse", In.Car, KeyCode.S, KeyCode.DownArrow),
            new(Bind.SteerLeft, 1, "Steer left", In.Car, KeyCode.A, KeyCode.LeftArrow), new(Bind.SteerRight, 1, "Steer right", In.Car, KeyCode.D, KeyCode.RightArrow),
            new(Bind.Brake, 1, "Brake", In.Car, KeyCode.Space), new(Bind.Handbrake, 1, "Handbrake", In.Car, KeyCode.LeftShift),
            new(Bind.GearUp, 1, "Gear up", In.Car, KeyCode.X), new(Bind.GearDown, 1, "Gear down", In.Car, KeyCode.Z),
            new(Bind.Neutral, 1, "Neutral", In.Car, KeyCode.N), new(Bind.CarView, 1, "Change view", In.Car, KeyCode.C),
            new(Bind.LookLeft, 1, "Look left", In.Car, KeyCode.Q), new(Bind.LookRight, 1, "Look right", In.Car, KeyCode.V),
            new(Bind.LookBack, 1, "Look back", In.Car, KeyCode.B), new(Bind.RecoverCar, 1, "Put back on wheels", In.Car, KeyCode.R),

            new(Bind.MachineForward, 2, "Forward", In.Machine, KeyCode.W, KeyCode.UpArrow), new(Bind.MachineBack, 2, "Back", In.Machine, KeyCode.S, KeyCode.DownArrow),
            new(Bind.MachineLeft, 2, "Turn left", In.Machine, KeyCode.A, KeyCode.LeftArrow), new(Bind.MachineRight, 2, "Turn right", In.Machine, KeyCode.D, KeyCode.RightArrow),
            new(Bind.ToolUp, 2, "Blade up, bucket in", In.Machine, KeyCode.Space), new(Bind.ToolDown, 2, "Blade down, bucket out", In.Machine, KeyCode.LeftControl),
            new(Bind.TiltLeft, 2, "Tilt blade left", In.Machine, KeyCode.Z), new(Bind.TiltRight, 2, "Tilt blade right", In.Machine, KeyCode.X),
            new(Bind.StickIn, 2, "Stick in", In.Machine, KeyCode.Mouse0), new(Bind.StickOut, 2, "Stick out", In.Machine, KeyCode.Mouse1),
            new(Bind.LookAround, 2, "Look around", In.Machine, KeyCode.LeftAlt, KeyCode.Mouse2), new(Bind.Cab, 2, "View from the cab", In.Machine, KeyCode.C),
            new(Bind.RecoverMachine, 2, "Recover", In.Machine, KeyCode.Backspace),

            new(Bind.Fly, 3, "Fly", In.All, KeyCode.Tab), new(Bind.FlyUp, 3, "Fly up", In.Air, KeyCode.E), new(Bind.FlyDown, 3, "Fly down", In.Air, KeyCode.Q),
            new(Bind.ResetCity, 3, "Reset city (flying)", In.Air, KeyCode.R), new(Bind.Map, 3, "Map", In.All, KeyCode.M), new(Bind.Help, 3, "Show controls", In.All, KeyCode.H),
            new(Bind.Bot, 3, "Practice bot", In.All, KeyCode.G), new(Bind.NextSong, 3, "Next song", In.All, KeyCode.Period),
            new(Bind.TimeOfDay, 3, "Time of day", In.All, KeyCode.F6), new(Bind.Hud, 3, "Hide the HUD", In.All, KeyCode.F9),
        };

        // The game and its tools keep these
        static readonly KeyCode[] Kept = { KeyCode.Escape, KeyCode.Return, KeyCode.Delete, KeyCode.F2, KeyCode.F3, KeyCode.F5, KeyCode.F7, KeyCode.F8, KeyCode.F10 };
        static readonly KeyCode[] Offered = ((KeyCode[])Enum.GetValues(typeof(KeyCode))).Where(k => k != KeyCode.None && k < KeyCode.Joystick1Button0).Distinct().ToArray();

        const string SavedKeys = "CRBoom_Keys", SavedFoot = "CRBoom_LookFoot", SavedVehicle = "CRBoom_LookVehicle", SavedSteer = "CRBoom_Steering";
        public const float Slowest = .25f, Fastest = 2.5f;

        static readonly KeyCode[] now = new KeyCode[Rows.Length * 2];
        static readonly int[] at = new int[Rows.Length];                          // the row of each Bind
        static readonly Dictionary<KeyCode, string> names = new();
        static float foot, vehicle, steering;

        static Keys()
        {
            for (int i = 0; i < Rows.Length; i++) at[(int)Rows[i].id] = i;
            Load();
        }

        // ---------------------------------------------------------------- Asked every frame
        /// <summary>The menu is waiting for a key, so that key must not also do something.</summary>
        public static bool Listening { get; internal set; }

        public static bool Held(Bind b) => !Listening && (Input.GetKey(Get(b, 0)) || Input.GetKey(Get(b, 1)));
        public static bool Down(Bind b) => !Listening && (Input.GetKeyDown(Get(b, 0)) || Input.GetKeyDown(Get(b, 1)));
        /// <summary>1, -1, or 0 for neither or both.</summary>
        public static float Axis(Bind plus, Bind minus) => (Held(plus) ? 1 : 0) - (Held(minus) ? 1 : 0);

        // ---------------------------------------------------------------- Speeds, 1 is the usual
        /// <summary>Mouse speed on foot and flying.</summary>
        public static float FootLook { get => foot; set => Speed(ref foot, value, SavedFoot); }
        /// <summary>Mouse speed in cars and machines.</summary>
        public static float VehicleLook { get => vehicle; set => Speed(ref vehicle, value, SavedVehicle); }
        /// <summary>How sharply the keys steer.</summary>
        public static float Steering { get => steering; set => Speed(ref steering, value, SavedSteer); }

        static void Speed(ref float speed, float value, string saved)
        {
            value = Mathf.Clamp(Mathf.Round(value * 20) / 20, Slowest, Fastest);
            if (Mathf.Approximately(value, speed)) return;
            speed = value;
            PlayerPrefs.SetFloat(saved, value);                                   // written to disk when the page closes
        }

        // ---------------------------------------------------------------- Changing them
        public static KeyCode Get(Bind b, int slot) => now[at[(int)b] * 2 + slot];

        public static bool MayUse(KeyCode key) => Array.IndexOf(Kept, key) < 0;

        /// <summary>The key that went down in this frame, or none.</summary>
        internal static KeyCode Pressed()
        {
            foreach (var key in Offered) if (Input.GetKeyDown(key)) return key;
            return KeyCode.None;
        }

        /// <summary>Puts an action on a key and saves. Whatever used that key in the same place loses it; its name is returned.</summary>
        public static string Set(Bind b, int slot, KeyCode key)
        {
            string lost = null;
            int mine = at[(int)b];
            if (key != KeyCode.None)
                for (int i = 0; i < now.Length; i++)
                {
                    if (now[i] != key || (Rows[i / 2].where & Rows[mine].where) == 0) continue;
                    now[i] = KeyCode.None;
                    if (i / 2 != mine) lost = lost == null ? Rows[i / 2].name : lost + " and " + Rows[i / 2].name;
                }
            now[mine * 2 + slot] = key;
            Save();
            return lost;
        }

        public static void Defaults()
        {
            Usual();
            FootLook = VehicleLook = Steering = 1;
            Save();
        }

        static void Usual()
        {
            for (int i = 0; i < Rows.Length; i++) { now[i * 2] = Rows[i].first; now[i * 2 + 1] = Rows[i].second; }
        }

        // Only what differs from the usual keys is written, so a later version can add or move keys
        static void Save()
        {
            var changed = Rows.Where((r, i) => now[i * 2] != r.first || now[i * 2 + 1] != r.second);
            PlayerPrefs.SetString(SavedKeys, string.Join(";", changed.Select(r => $"{r.id}={(int)Get(r.id, 0)},{(int)Get(r.id, 1)}")));
            PlayerPrefs.Save();
        }

        internal static void Load()
        {
            Usual();
            foreach (var part in PlayerPrefs.GetString(SavedKeys, "").Split(';'))
            {
                var two = part.Split('=', ',');
                if (two.Length != 3 || !Enum.TryParse(two[0], out Bind b) || !Enum.IsDefined(typeof(Bind), b)
                    || !int.TryParse(two[1], out int first) || !int.TryParse(two[2], out int second)) continue;
                now[at[(int)b] * 2] = (KeyCode)first;
                now[at[(int)b] * 2 + 1] = (KeyCode)second;
            }
            static float Read(string saved) => Mathf.Clamp(PlayerPrefs.GetFloat(saved, 1), Slowest, Fastest);
            foot = Read(SavedFoot); vehicle = Read(SavedVehicle); steering = Read(SavedSteer);
        }

        // ---------------------------------------------------------------- What to call them on the screen
        /// <summary>The key to press for this, as it is written on the keyboard.</summary>
        public static string Label(Bind b)
        {
            var key = Get(b, 0);
            if (key == KeyCode.None) key = Get(b, 1);
            return key == KeyCode.None ? "no key" : Name(key);
        }

        /// <summary>"WASD", or "Up Left Down Right".</summary>
        public static string Label(Bind a, Bind b, Bind c, Bind d)
        {
            var all = new[] { Label(a), Label(b), Label(c), Label(d) };
            return string.Join(all.All(n => n.Length == 1) ? "" : " ", all);
        }

        public static string Name(KeyCode key)
        {
            if (names.TryGetValue(key, out var name)) return name;
            return names[key] = key switch
            {
                KeyCode.None => "",
                >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((char)key).ToString(),
                >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => "Num " + (key - KeyCode.Keypad0),
                KeyCode.KeypadPeriod => "Num .", KeyCode.KeypadDivide => "Num /", KeyCode.KeypadMultiply => "Num *",
                KeyCode.KeypadMinus => "Num -", KeyCode.KeypadPlus => "Num +", KeyCode.KeypadEnter => "Num Enter",
                KeyCode.Mouse0 => "Left click", KeyCode.Mouse1 => "Right click", KeyCode.Mouse2 => "Middle click",
                >= KeyCode.Mouse3 and <= KeyCode.Mouse6 => "Mouse " + (key - KeyCode.Mouse0 + 1),
                KeyCode.LeftShift => "Shift", KeyCode.RightShift => "Right Shift", KeyCode.LeftControl => "Ctrl", KeyCode.RightControl => "Right Ctrl",
                KeyCode.LeftAlt => "Alt", KeyCode.RightAlt => "Right Alt",
                KeyCode.UpArrow => "Up", KeyCode.DownArrow => "Down", KeyCode.LeftArrow => "Left", KeyCode.RightArrow => "Right",
                KeyCode.PageUp => "Page Up", KeyCode.PageDown => "Page Down", KeyCode.CapsLock => "Caps Lock",
                >= KeyCode.JoystickButton0 and <= KeyCode.JoystickButton19 => "Button " + (key - KeyCode.JoystickButton0 + 1),
                > KeyCode.Space and < KeyCode.A => ((char)key).ToString(),        // . , / ; and the like
                _ => key.ToString()
            };
        }
    }
}
