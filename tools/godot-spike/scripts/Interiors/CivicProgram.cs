// Authored public room programs, identified by the room's stable catalog ID on each floor.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.GodotSpike
{
    internal sealed record CivicProgram(int Round, string Kit, string Room, string Role, string Primary,
        CivicLayout Layout, string Companion = null, string Seating = null)
    {
        private static readonly CivicProgram[] Original = {
            new(26,"high-school","classroom_","Classroom","civic-school-desk",CivicLayout.Classroom,"civic-teaching-board"),
            new(27,"high-school","science_lab","Laboratory","civic-wet-bench",CivicLayout.Benches),
            new(28,"hospital","ct","Imaging","civic-ct-gantry",CivicLayout.Imaging),
            new(29,"hotel","lobby","Concourse","civic-luggage-cart",CivicLayout.Single),
            new(30,"bank","vault","Vault","civic-deposit-bank",CivicLayout.Walls),
            new(31,"courthouse","courtroom_","Auditorium","civic-judicial-bench",CivicLayout.Court,"civic-witness-stand","civic-public-bench"),
            new(32,"train-station","waiting","Waiting","civic-station-bench",CivicLayout.Waiting,"civic-departure-board"),
            new(33,"church","nave","Chapel","civic-pew",CivicLayout.Nave),
            new(34,"church","chancel","Chapel","civic-altar",CivicLayout.Chancel,"civic-lectern"),
            new(35,"fire-station","turnout","LockerRoom","civic-turnout-locker",CivicLayout.Walls),
            new(36,"garage-workshop","workshop","Workshop","civic-vise-bench",CivicLayout.Single),
            new(37,"gym","spin_studio","Gym","civic-spin-bike",CivicLayout.Bikes),
            new(38,"gym","free_weights","Gym","civic-dumbbell-rack",CivicLayout.Walls),
            new(39,"print-works","press_room","ProductionHall","civic-sheet-press",CivicLayout.Presses),
            new(40,"brewery","fermentation","ProductionHall","civic-fermenter",CivicLayout.Tanks)
        };
        internal static readonly CivicProgram[] Facilities = {
            new(26,"dental-surgery","exam_","ExamRoom","civic-dental-unit",CivicLayout.Imaging),
            new(27,"vet-clinic","holding","Ward","civic-holding-kennel",CivicLayout.Walls),
            new(28,"ambulance-station","bay_","VehicleBay","civic-stretcher-dock",CivicLayout.Single),
            new(29,"high-school","computer_room","Classroom","civic-computer-pod",CivicLayout.Benches),
            new(30,"high-school","staff_workroom","Office","civic-faculty-copier",CivicLayout.Single),
            new(31,"hospital","theatre_","ExamRoom","civic-theatre-table",CivicLayout.Imaging),
            new(32,"hospital","scrub","CleanUtility","civic-scrub-trough",CivicLayout.Single),
            new(33,"hospital","ward_","ExamRoom","civic-ward-bed",CivicLayout.Ward),
            new(34,"hospital","ward_support","NurseStation","civic-chart-station",CivicLayout.Single),
            new(35,"hotel","linen","Storage","civic-linen-cart",CivicLayout.Single),
            new(36,"motel","linen_laundry","Utility","civic-flatwork-press",CivicLayout.Single),
            new(37,"town-hall","chamber","Auditorium","civic-delegate-console",CivicLayout.Chamber),
            new(38,"funeral-home","viewing","Chapel","civic-viewing-bier",CivicLayout.Imaging),
            new(39,"water-treatment","pump_plant","Utility","civic-pump-skid",CivicLayout.Presses),
            new(40,"bowling-alley","lane_hall","Gym","civic-tenpin-lane",CivicLayout.Bowling)
        };
        internal static readonly CivicProgram[] All = Original.Concat(Facilities).ToArray();
        private static readonly ILookup<string,CivicProgram> ByKit = All.ToLookup(p => p.Kit, StringComparer.Ordinal);
        internal static IEnumerable<CivicProgram> InKit(string kit) => ByKit[kit];
        internal bool Owns(string id, string role)
        {
            if (role != Role) return false;
            var name = id.AsSpan();
            int end = name.IndexOf('#');
            if (end >= 0) name = name[..end];
            if (name.Length > 3 && name[0] == 'l' && char.IsDigit(name[1]))
            {
                var floor = name.IndexOf('_');
                if (floor >= 0) name = name[(floor+1)..];
            }
            return Room.EndsWith('_') ? name.StartsWith(Room,StringComparison.Ordinal) : name.SequenceEqual(Room);
        }
    }

    internal enum CivicLayout { Single, Imaging, Walls, Classroom, Benches, Court, Waiting, Nave, Chancel, Bikes, Presses, Tanks, Ward, Chamber, Bowling }
}
