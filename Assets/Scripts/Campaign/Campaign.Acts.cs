using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // For whoever is making the game: straight to any act, from the list behind F7. What came before it is taken as done
    public partial class Campaign
    {
        public enum Act { None, CityHall, Cameras, Briefing, Penford, Chip, RallyCar, Quaker, OttosDrive, Greene, Mercy, Ride, Cannon, WayBack, Ribbon, CamBot, Fight, River }

        /// <summary>In the order they are played.</summary>
        public static readonly (Act act, string name)[] Acts =
        {
            (Act.CityHall, "City Hall walk"), (Act.Cameras, "Five cameras"), (Act.Briefing, "Penford briefing"), (Act.Penford, "Penford plant"),
            (Act.Chip, "C5 chip"), (Act.RallyCar, "Rally car crash"), (Act.Quaker, "Quaker load"), (Act.OttosDrive, "Drive with Otto"),
            (Act.Greene, "Greene Square"), (Act.Mercy, "Otto to Mercy"), (Act.Ride, "Mayor's ride"), (Act.Cannon, "Cannon"),
            (Act.WayBack, "Tower and zip line"), (Act.Ribbon, "Ribbon cutting"), (Act.CamBot, "CamBot rises"), (Act.Fight, "CamBot fight"), (Act.River, "River ending"),
        };

        static Act jump;                                                          // where the mission that is loading is to be entered, until it gets there

        static Mission MissionOf(Act a) => a <= Act.Cameras ? Mission.Course : a <= Act.Penford ? Mission.Demolition : a <= Act.RallyCar ? Mission.DataCenter
            : a <= Act.OttosDrive ? Mission.Delivery : a <= Act.Mercy ? Mission.Renewal : Mission.Demonstration;

        /// <summary>A fresh city, at the start of this act.</summary>
        public static void Jump(Act to)
        {
            var session = FindAnyObjectByType<SessionManager>();
            if (to == Act.None || !session || session.Active || Loading) return;
            Forget();                                                             // no lost packages: the talk at Quaker is only for the first try
            Begin(MissionOf(to));
            me.prepared = null;
            atPlant = to == Act.Penford;
            delivered = to == Act.OttosDrive;
            atCannon = to >= Act.Cannon;
            ribbonCut = to >= Act.CamBot;
            jump = to;
            Debug.Log($"CAMPAIGN jump to {to}");
        }

        /// <summary>True once, if this is the act that was asked for.</summary>
        static bool At(Act a)
        {
            if (jump != a) return false;
            jump = Act.None;
            return true;
        }

        // Beside the cannon, the shot fired and the Mayor about to leave
        void AfterTheShot(RallyCar car)
        {
            StandAt(Places.Beside(HillCar, HillCarYaw, 2.4f), HillCarYaw - 45);
            if (car) CampaignCars.Put(car, HillCar, HillCarYaw);
            Overlook();
            PlaceMayor(HillGun - Way(HillGunYaw) * BehindGun, HillGunYaw);
        }

        // He waits for CamBot at City Hall, with nothing prepared. A tree lost brings him back to this
        void BeforeTheFight()
        {
            prepared = new Prepared { at = Places.Floor(YouAtTable) + Vector3.up * .2f, yaw = 52.6f };
            var church = FindObjectsByType<BreakableBuilding>().FirstOrDefault(b => b.name == "First Presbyterian Church");
            if (church) prepared.fallen.Add(Key(church));
            ClearLot();
        }
    }
}
