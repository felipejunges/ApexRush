using System.Collections.Generic;
using Avalonia.Media;

namespace ApexRush.Models;

public enum SceneryKind
{
    Trees,
    Rocks,
    Buildings,
    Cactus,
    Snow
}

/// <summary>
/// Static description of a circuit. The segment between control point 0 and 1 is the main straight
/// (start/finish line and DRS zone live there).
/// </summary>
public sealed class TrackDefinition : System.ComponentModel.INotifyPropertyChanged
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required Vec2[] ControlPoints { get; init; }
    public double Width { get; init; } = 17;
    public Color GrassColor { get; init; } = Color.FromRgb(58, 122, 52);
    public Color SceneryColor { get; init; } = Color.FromRgb(30, 80, 30);
    public SceneryKind Scenery { get; init; } = SceneryKind.Trees;

    /// <summary>
    /// Figure-of-eight layout: the track crosses itself once, on a bridge. The section that comes later in the lap
    /// runs over the bridge.
    /// </summary>
    public bool HasBridge { get; init; }

    /// <summary>Figure-of-eight crossing at ground level: cars can collide in the middle.</summary>
    public bool HasLevelCrossing { get; init; }

    /// <summary>
    /// Street circuit: barriers this far (m) beyond the asphalt edge on both sides. 0 = open run-off, no walls (unless <see cref="OuterWall"/>).
    /// Hitting a wall stops the car and damages it.
    /// </summary>
    public double WallMargin { get; init; }

    /// <summary>
    /// Oval: a wall on the outside of the track only (the side away from the infield), <see cref="WallMargin"/> m
    /// beyond the edge; 0 = right at the edge of the asphalt.
    /// </summary>
    public bool OuterWall { get; init; }

    /// <summary>
    /// Walls on parts of the track only: the side (-1 left, +1 right) and points along the wall (metres from the start line, metres beyond
    /// the edge), straight in between. The pit wall is added by itself.
    /// </summary>
    public (int Side, (double S, double Margin)[] Points)[] WallSections { get; init; } = [];

    /// <summary>
    /// Asphalt run-off beside the track: the side (-1 left, +1 right) and points along it (metres from the start line, width in metres
    /// beyond the edge). A car there is not off the track: it keeps its grip and speed.
    /// </summary>
    public (int Side, (double S, double Width)[] Points)[] RunOffs { get; init; } = [];

    /// <summary>Which side of the main straight the pit lane is placed (+1 / -1).</summary>
    public int PitSide { get; init; } = -1;

    /// <summary>
    /// Where the pit road leaves the track, in metres before the start line (it then runs around the last corner beside
    /// the track). 0 = automatic: on the main straight. The pit boxes stay on the main straight either way.
    /// </summary>
    public double PitEntryBefore { get; init; }

    /// <summary>
    /// Where the pit road is back at the edge of the track, in metres after the start line (it then runs past the first corners).
    /// 0 = automatic: on the main straight. The pit boxes stay on the main straight either way.
    /// </summary>
    public double PitExitAfter { get; init; }

    /// <summary>
    /// Stretches (metres from the start line, negative = before it) where the pit road does not follow the track but runs in a smooth
    /// curve of its own from one end to the other: straight on past a chicane, or across the inside of a corner. It goes through the points
    /// of Via (track coordinates), when there are any.
    /// </summary>
    public (double From, double To, (double X, double Y)[] Via)[] PitShortcuts { get; init; } = [];

    /// <summary>A wall beside the pit road on the <see cref="PitShortcuts"/> too, on the side of the track.</summary>
    public bool PitShortcutWalls { get; init; }

    /// <summary>The pit wall goes on before the pit entry, on the same side of the track, from this many metres before the start line. 0 = none.</summary>
    public double WallBeforePits { get; init; }

    /// <summary>The pit wall starts again after the pit exit, on the same side of the track, up to this many metres after the start line. 0 = none.</summary>
    public double WallAfterPits { get; init; }

    /// <summary>
    /// Typical fuel burn here relative to the nominal rate (<see cref="Physics.FullTankRange"/>), measured with Hard computer
    /// drivers. For the fuel estimate until the player has done a clean lap.
    /// </summary>
    public double FuelBurn { get; init; } = 0.8;

    /// <summary>Typical race speed (m/s, winner's average, Hard): how far a timed race goes, for the fuel estimate in the menu.</summary>
    public double RaceSpeed { get; init; } = 48;

    private Track? _built;
    public Track Build() => _built ??= new Track(this);

    public string LengthText => $"{Build().Length / 1000:0.00} km";

    /// <summary>The player's fastest lap here, for the track list.</summary>
    public string RecordText => LapRecords.Text(Name);

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public TrackDefinition()
    {
        LapRecords.Changed += track =>
        {
            if (track == Name) PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(RecordText)));
        };
    }
}

public static class TrackLibrary
{
    private static Vec2[] Scale(double k, params (double x, double y)[] pts)
    {
        var r = P(pts);
        for (var i = 0; i < r.Length; i++) r[i] = new Vec2(r[i].X * k, r[i].Y * k);
        return r;
    }

    private static Vec2[] P(params (double x, double y)[] pts)
    {
        var r = new Vec2[pts.Length];
        for (var i = 0; i < pts.Length; i++) r[i] = new Vec2(pts[i].x, pts[i].y);
        return r;
    }

    public static IReadOnlyList<TrackDefinition> All { get; } = new List<TrackDefinition>
    {
        new()
        {
            Name = "Brazil",
            Description = "Traced from the real anticlockwise classic (scaled down): the plunging left-right S after the start, the curving long left onto the back straight, the lake descent, the twisty infield with the tight hairpin, then the flat-out uphill curve back to the line.",
            ControlPoints = P(
                (0, 0), (85, 331), (93, 353), (104, 370), (114, 379), (123, 383), (134, 382), (167, 352), (174, 345),
                (184, 342), (195, 344), (214, 356), (234, 365), (256, 370), (280, 370), (302, 366), (322, 356), (341, 343),
                (356, 325), (370, 300), (388, 243), (404, 185), (415, 146), (424, 108), (428, 86), (444, 28), (459, -30),
                (475, -88), (490, -140), (494, -161), (491, -174), (485, -183), (477, -189), (455, -195), (402, -204), (379, -204),
                (355, -197), (336, -186), (320, -170), (283, -122), (248, -74), (213, -25), (177, 23), (162, 40), (141, 48),
                (119, 49), (97, 45), (76, 36), (63, 25), (57, 15), (49, -15), (41, -62), (40, -85), (41, -95),
                (48, -103), (57, -107), (68, -106), (91, -92), (100, -86), (113, -83), (124, -85), (134, -90), (141, -98),
                (145, -107), (147, -118), (144, -128), (106, -170), (91, -186), (79, -205), (71, -233), (67, -253), (67, -264),
                (71, -273), (80, -279), (90, -279), (108, -265), (145, -224), (163, -211), (184, -203), (206, -201), (228, -205),
                (248, -216), (284, -264), (315, -315), (330, -340), (334, -349), (333, -360), (327, -368), (307, -378), (259, -396),
                (247, -399), (218, -397), (182, -390), (158, -383), (106, -359), (85, -345), (68, -330), (52, -308), (43, -288),
                (28, -230), (14, -171), (0, -113), (-5, -85), (-7, -63), (-6, -40)),
            Width = 17,
            GrassColor = Color.FromRgb(66, 130, 58), SceneryColor = Color.FromRgb(40, 92, 44),
            Scenery = SceneryKind.Trees, FuelBurn = 0.71, RaceSpeed = 44, PitSide = -1,
            // The real way out: inside the S and the long left after it, joining on the back straight.
            PitExitAfter = 680, PitShortcutWalls = true, WallBeforePits = 410, PitShortcuts = [(190, 480, [(104.6, 338.5), (117.2, 354.9), (136.9, 352.9), (154.1, 341.1), (169.4, 326.3), (187, 314), (207, 316), (225, 327), (243, 338), (263, 346), (284, 348)])]
        },
        new()
        {
            Name = "Florida",
            Description = "Traced from the real superspeedway tri-oval (scaled down): two huge sweeping turns, a long back straight and a kinked front stretch, with the outside wall right at the edge of the asphalt. Flat out almost everywhere - slipstream and DRS decide it.",
            ControlPoints = P(
                (0, 0), (-272, 206), (-291, 232), (-298, 244), (-318, 281), (-328, 301), (-335, 322), (-354, 380), (-363, 410),
                (-376, 457), (-390, 517), (-405, 576), (-420, 635), (-436, 695), (-444, 736), (-447, 761), (-450, 790), (-451, 819),
                (-449, 843), (-446, 866), (-436, 897), (-428, 918), (-414, 943), (-401, 961), (-380, 985), (-364, 1001), (-347, 1015),
                (-324, 1029), (-303, 1040), (-274, 1052), (-253, 1058), (-232, 1062), (-198, 1065), (-176, 1065), (-142, 1060), (-121, 1054),
                (-100, 1047), (-79, 1038), (-60, 1028), (-38, 1012), (-21, 998), (4, 975), (21, 955), (57, 907), (94, 857),
                (130, 808), (166, 758), (202, 709), (238, 660), (274, 610), (310, 561), (346, 511), (382, 462), (418, 412),
                (454, 363), (490, 313), (511, 286), (530, 256), (543, 232), (553, 209), (561, 186), (567, 165), (571, 142),
                (573, 120), (573, 87), (570, 65), (560, 28), (552, 7), (534, -24), (522, -43), (500, -69), (484, -83),
                (454, -106), (435, -117), (412, -128), (391, -135), (359, -142), (338, -145), (315, -146), (293, -144), (272, -141),
                (247, -135), (216, -125), (191, -114), (137, -85), (118, -74), (74, -46), (22, -14)),
            Width = 21,
            GrassColor = Color.FromRgb(74, 140, 64), SceneryColor = Color.FromRgb(44, 100, 50),
            Scenery = SceneryKind.Trees, FuelBurn = 0.81, RaceSpeed = 69, PitSide = -1, OuterWall = true, WallMargin = 0
        },
        new()
        {
            Name = "California",
            Description = "Traced from the real seaside street circuit (scaled down): the curving harbour-front straight, a run of square city-block corners around the fountain and the slow hairpin back onto the front. Walls close, overtaking hard.",
            ControlPoints = P(
                (0, 0), (-209, 145), (-233, 159), (-255, 169), (-278, 177), (-310, 185), (-338, 190), (-367, 192), (-408, 189),
                (-442, 183), (-474, 172), (-516, 154), (-571, 127), (-626, 100), (-666, 81), (-712, 56), (-766, 26), (-799, 8),
                (-809, 4), (-819, 5), (-834, 23), (-848, 41), (-871, 55), (-894, 63), (-910, 65), (-919, 69), (-925, 78),
                (-933, 86), (-944, 87), (-953, 81), (-957, 72), (-960, 61), (-984, 45), (-996, 34), (-1016, 20), (-1036, 8),
                (-1043, 0), (-1046, -11), (-1040, -33), (-1030, -55), (-1020, -76), (-998, -107), (-991, -115), (-981, -118), (-930, -88),
                (-877, -57), (-825, -26), (-771, 4), (-718, 34), (-680, 54), (-670, 58), (-659, 58), (-651, 52), (-640, 31),
                (-634, 9), (-633, -2), (-635, -13), (-634, -74), (-634, -135), (-633, -189), (-632, -200), (-626, -209), (-616, -212),
                (-555, -213), (-521, -213), (-460, -216), (-399, -217), (-350, -217), (-289, -212), (-228, -207), (-167, -203), (-106, -196),
                (-95, -195), (-82, -189), (-74, -182), (-68, -173), (-64, -150), (-66, -127), (-67, -103), (-64, -80), (-55, -61),
                (-48, -53), (-27, -42), (-4, -39), (7, -39), (16, -34), (20, -24), (16, -14)),
            Width = 15,
            GrassColor = Color.FromRgb(96, 112, 96), SceneryColor = Color.FromRgb(150, 140, 130),
            Scenery = SceneryKind.Buildings, FuelBurn = 0.73, RaceSpeed = 43, PitSide = 1
        },
        new()
        {
            Name = "Wisconsin",
            Description = "Traced from the real parkland classic (scaled down): huge straights broken by 90-degree corners, the twisty middle section, the long right-hand carousel, the flat-out kink and the climb to the line.",
            ControlPoints = P(
                (0, 0), (16, 785), (17, 822), (13, 844), (3, 862), (-15, 875), (-39, 882), (-99, 893), (-158, 904),
                (-184, 909), (-244, 913), (-273, 914), (-296, 912), (-306, 908), (-314, 900), (-320, 891), (-324, 879), (-320, 819),
                (-313, 759), (-304, 699), (-301, 677), (-293, 636), (-288, 610), (-278, 572), (-260, 514), (-244, 461), (-222, 405),
                (-201, 348), (-188, 313), (-180, 285), (-170, 247), (-163, 214), (-155, 164), (-150, 135), (-149, 122), (-152, 112),
                (-160, 104), (-172, 102), (-233, 104), (-293, 107), (-332, 109), (-343, 110), (-353, 115), (-362, 128), (-360, 188),
                (-356, 248), (-357, 270), (-361, 282), (-367, 293), (-414, 331), (-461, 369), (-508, 406), (-555, 444), (-566, 453),
                (-572, 462), (-575, 472), (-567, 493), (-531, 541), (-517, 559), (-508, 573), (-502, 590), (-501, 617), (-506, 640),
                (-516, 660), (-530, 677), (-548, 690), (-569, 698), (-591, 700), (-613, 698), (-634, 691), (-652, 679), (-666, 662),
                (-675, 647), (-690, 589), (-703, 530), (-716, 472), (-727, 412), (-730, 380), (-727, 358), (-717, 338), (-705, 320),
                (-682, 289), (-645, 242), (-625, 219), (-599, 193), (-582, 176), (-567, 160), (-553, 140), (-540, 119), (-513, 65),
                (-503, 45), (-488, 14), (-478, -11), (-461, -69), (-448, -116), (-444, -127), (-434, -136), (-423, -140), (-396, -136),
                (-369, -128), (-339, -117), (-318, -106), (-300, -92), (-283, -75), (-264, -58), (-246, -46), (-227, -42), (-204, -43),
                (-146, -59), (-109, -70), (-71, -76), (-49, -77), (-27, -74), (-17, -69), (-7, -58), (-1, -28)),
            Width = 17,
            GrassColor = Color.FromRgb(60, 128, 52), SceneryColor = Color.FromRgb(32, 88, 38),
            Scenery = SceneryKind.Trees, FuelBurn = 0.74, RaceSpeed = 48, PitSide = 1
        },
        new()
        {
            Name = "Georgia",
            Description = "Traced from the real rolling hill course (scaled down): the fast uphill first corner, the snaking esses, the long back straight into the tight chicane and the fast blind drop onto the front straight.",
            ControlPoints = P(
                (0, 0), (246, 155), (272, 174), (288, 189), (301, 207), (310, 228), (309, 250), (302, 272), (294, 293),
                (283, 312), (277, 321), (235, 363), (218, 381), (205, 400), (195, 421), (189, 444), (187, 454), (181, 463),
                (170, 471), (164, 479), (159, 490), (153, 499), (145, 505), (134, 508), (115, 522), (102, 536), (90, 555),
                (80, 575), (73, 597), (68, 619), (58, 638), (42, 655), (12, 668), (-13, 684), (-29, 699), (-44, 720),
                (-66, 736), (-89, 745), (-100, 750), (-108, 757), (-113, 766), (-116, 809), (-120, 869), (-123, 898), (-125, 958),
                (-125, 1000), (-123, 1060), (-120, 1120), (-118, 1142), (-120, 1164), (-130, 1183), (-141, 1192), (-163, 1198), (-217, 1202),
                (-227, 1202), (-237, 1198), (-245, 1191), (-249, 1182), (-244, 1122), (-241, 1100), (-233, 1059), (-228, 1005), (-230, 945),
                (-236, 885), (-244, 826), (-251, 766), (-259, 707), (-267, 647), (-275, 588), (-278, 561), (-280, 539), (-280, 515),
                (-279, 492), (-275, 461), (-265, 406), (-248, 349), (-233, 291), (-217, 233), (-211, 211), (-211, 201), (-214, 191),
                (-230, 175), (-238, 168), (-242, 158), (-243, 148), (-226, 111), (-216, 91), (-199, 64), (-183, 47), (-165, 34),
                (-111, 7), (-84, -5), (-62, -12), (-40, -12), (-16, -7)),
            Width = 17,
            GrassColor = Color.FromRgb(72, 126, 56), SceneryColor = Color.FromRgb(50, 96, 42),
            Scenery = SceneryKind.Trees, FuelBurn = 0.74, RaceSpeed = 50, PitSide = 1
        },
        new()
        {
            Name = "Monaco",
            Description = "Traced from the real harbour streets (scaled down; the slowest corners opened up a little): the climb after the first corner, the casino square, the famous hairpin, the long tunnel sweep, the harbour chicane, the swimming pool and the final corners. Qualifying is everything.",
            ControlPoints = P(
                (0, 0), (-39, -249), (-36, -271), (-27, -302), (-23, -323), (-21, -333), (-15, -341), (45, -351), (67, -355),
                (126, -371), (159, -380), (204, -387), (226, -392), (269, -413), (289, -421), (322, -430), (332, -432), (354, -433),
                (375, -439), (393, -451), (408, -468), (413, -476), (415, -486), (413, -508), (405, -529), (400, -538), (380, -554),
                (373, -562), (369, -571), (368, -581), (376, -601), (412, -651), (449, -699), (464, -720), (471, -727), (481, -731),
                (490, -728), (499, -716), (507, -709), (517, -709), (528, -716), (551, -724), (564, -728), (574, -728), (582, -722),
                (585, -713), (582, -651), (579, -623), (573, -598), (564, -572), (554, -547), (540, -523), (525, -501), (507, -480),
                (489, -463), (471, -449), (453, -436), (434, -425), (381, -398), (348, -386), (326, -380), (268, -370), (258, -367),
                (251, -360), (246, -351), (237, -346), (227, -347), (218, -351), (157, -343), (101, -336), (41, -327), (31, -325),
                (18, -308), (8, -288), (2, -267), (-2, -244), (-2, -216), (1, -201), (7, -193), (20, -183), (27, -175),
                (37, -115), (42, -93), (45, -80), (44, -70), (34, -60), (29, -52), (37, -19), (49, 6), (61, 24),
                (76, 40), (97, 52), (105, 57), (110, 66), (108, 76), (100, 82), (79, 88), (57, 90), (48, 87),
                (42, 78), (36, 57), (23, 40), (11, 21)),
            Width = 14,
            GrassColor = Color.FromRgb(104, 108, 112), SceneryColor = Color.FromRgb(170, 160, 150),
            Scenery = SceneryKind.Buildings, FuelBurn = 0.69, RaceSpeed = 40, PitSide = 1, WallMargin = 2.5
        },
        new()
        {
            Name = "Italy",
            Description = "Traced from the real temple of speed (scaled down): huge straights broken only by the first chicane, the long right, the second chicane, the two Lesmo rights, the fast left-right-left and the endless final curve. Low drag, late braking.",
            ControlPoints = P(
                (0, 0), (46, -464), (51, -524), (57, -584), (62, -644), (67, -703), (69, -717), (73, -726), (88, -731),
                (97, -736), (101, -746), (87, -804), (81, -832), (80, -865), (84, -925), (87, -966), (92, -992), (99, -1018),
                (108, -1039), (119, -1058), (137, -1083), (156, -1103), (178, -1121), (201, -1136), (221, -1147), (241, -1156), (262, -1163),
                (291, -1171), (314, -1175), (339, -1178), (399, -1183), (459, -1187), (518, -1192), (578, -1195), (610, -1196), (620, -1198),
                (628, -1205), (633, -1220), (639, -1229), (687, -1239), (745, -1258), (802, -1277), (853, -1293), (875, -1296), (897, -1290),
                (914, -1276), (924, -1256), (931, -1197), (937, -1137), (942, -1077), (943, -1067), (940, -1057), (934, -1048), (882, -1019),
                (829, -990), (777, -961), (724, -932), (674, -900), (627, -862), (582, -822), (537, -783), (491, -744), (446, -704),
                (401, -665), (355, -626), (311, -587), (304, -580), (301, -570), (303, -543), (303, -520), (297, -499), (285, -480),
                (268, -465), (260, -459), (254, -450), (245, -391), (237, -332), (230, -272), (224, -212), (218, -153), (211, -93),
                (205, -33), (199, 26), (193, 86), (186, 146), (180, 205), (174, 265), (168, 287), (156, 303), (137, 315),
                (115, 321), (93, 317), (72, 308), (54, 296), (38, 280), (25, 261), (15, 240), (6, 213), (2, 184),
                (0, 162), (-1, 102), (-1, 42)),
            Width = 18,
            GrassColor = Color.FromRgb(70, 136, 60), SceneryColor = Color.FromRgb(36, 96, 40),
            Scenery = SceneryKind.Trees, FuelBurn = 0.77, RaceSpeed = 51, PitSide = 1
        },
        new()
        {
            Name = "Belgium",
            Description = "Traced from the real forest classic (scaled down): the tight right hairpin after the start, the " +
                          "plunge and climb of the famous compression, the very long straight, the downhill hairpin, the double left, " +
                          "the flat-out sweepers home and the last-corner chicane.",
            ControlPoints = P(
                (0, 0), (-153, -274), (-149, -283), (-140, -287), (-130, -284), (-110, -276), (-57, -248), (-6, -216), (40, -178),
                (56, -162), (95, -117), (134, -71), (173, -25), (218, 13), (257, 57), (264, 78), (267, 99), (290, 154),
                (322, 205), (355, 255), (386, 306), (405, 362), (422, 420), (439, 478), (455, 535), (472, 593), (488, 651),
                (505, 709), (521, 766), (538, 824), (528, 877), (510, 889), (504, 898), (501, 907), (501, 917), (506, 939),
                (517, 997), (514, 1007), (509, 1015), (502, 1022), (483, 1034), (434, 1068), (385, 1102), (335, 1137), (315, 1144),
                (305, 1144), (296, 1140), (288, 1134), (282, 1126), (279, 1116), (279, 1106), (281, 1097), (286, 1088), (293, 1081),
                (312, 1070), (363, 1038), (379, 1023), (383, 1014), (384, 1004), (382, 995), (375, 974), (356, 917), (341, 859),
                (330, 800), (319, 741), (307, 682), (295, 664), (279, 649), (258, 641), (236, 639), (177, 642), (157, 650),
                (139, 663), (124, 679), (113, 698), (104, 718), (81, 774), (59, 829), (36, 885), (0, 930), (-21, 934),
                (-42, 929), (-61, 918), (-82, 910), (-103, 911), (-123, 921), (-137, 938), (-169, 988), (-202, 1039), (-252, 1056),
                (-270, 1043), (-319, 1008), (-335, 993), (-345, 973), (-348, 952), (-345, 930), (-337, 909), (-312, 855), (-300, 837),
                (-286, 819), (-245, 776), (-199, 737), (-147, 708), (-94, 680), (-42, 651), (1, 609), (13, 591), (24, 571),
                (49, 517), (71, 461), (74, 440), (70, 418), (63, 397), (42, 341), (20, 285), (4, 227), (-2, 168),
                (-7, 108), (21, 69), (28, 63), (30, 53), (26, 44), (15, 25)),
            Width = 17,
            GrassColor = Color.FromRgb(52, 116, 50), SceneryColor = Color.FromRgb(26, 72, 32),
            Scenery = SceneryKind.Trees, FuelBurn = 0.73, RaceSpeed = 48, PitSide = 1,
            // The real way out: round the inside of the first hairpin, joining on the way down.
            PitExitAfter = 325, PitShortcutWalls = true, PitShortcuts = [(95, 282, [(-105.6, -212.2), (-111.6, -221.6), (-116.3, -231.3), (-121.9, -241.4), (-124.6, -251.7), (-116.4, -256.3), (-105.7, -253.1), (-95.9, -249), (-87, -244)])]
        },
        new()
        {
            Name = "Britain",
            Description = "Traced from the real former airfield (scaled down): fast and flowing, the quick right after the start, the slow loop and the long rights, the famous high-speed left-right-left-right sequence onto the long straight, and the fast finish.",
            ControlPoints = P(
                (0, 0), (216, -280), (223, -288), (234, -294), (256, -298), (278, -299), (337, -290), (360, -287), (382, -288),
                (404, -293), (424, -303), (471, -340), (518, -378), (536, -392), (545, -397), (555, -399), (565, -395), (586, -339),
                (592, -317), (598, -309), (607, -304), (617, -306), (630, -324), (639, -345), (645, -367), (650, -389), (653, -412),
                (652, -435), (648, -445), (626, -467), (608, -483), (564, -524), (519, -564), (475, -604), (430, -644), (386, -685),
                (341, -724), (296, -764), (278, -777), (256, -782), (234, -779), (224, -774), (216, -766), (211, -756), (206, -707),
                (203, -694), (196, -683), (187, -675), (178, -670), (166, -668), (145, -675), (130, -691), (127, -701), (128, -722),
                (155, -776), (173, -813), (185, -832), (201, -850), (218, -866), (237, -880), (256, -891), (278, -899), (304, -904),
                (364, -910), (424, -916), (483, -921), (543, -926), (585, -929), (608, -930), (629, -924), (648, -912), (663, -895),
                (676, -862), (690, -813), (696, -791), (702, -760), (706, -732), (711, -672), (714, -612), (715, -566), (719, -544),
                (729, -519), (743, -494), (749, -481), (750, -458), (729, -402), (723, -380), (722, -358), (728, -336), (747, -310),
                (756, -298), (763, -276), (761, -254), (754, -241), (738, -225), (705, -204), (686, -193), (669, -178), (638, -126),
                (609, -74), (581, -21), (553, 32), (525, 85), (497, 138), (468, 191), (437, 242), (409, 285), (392, 308),
                (378, 326), (363, 339), (342, 347), (319, 348), (298, 341), (280, 328), (267, 310), (258, 289), (244, 261),
                (226, 234), (207, 210), (190, 191), (166, 166), (149, 147), (115, 106), (107, 99), (97, 98), (74, 117),
                (65, 123), (55, 124), (45, 120), (29, 105), (15, 87), (3, 68), (-5, 45), (-9, 23), (-8, 13)),
            Width = 18,
            GrassColor = Color.FromRgb(78, 134, 66), SceneryColor = Color.FromRgb(120, 124, 118),
            Scenery = SceneryKind.Rocks, FuelBurn = 0.71, RaceSpeed = 46, PitSide = 1
        },
        new()
        {
            Name = "Indiana",
            Description = "Traced from the real rectangle (scaled down): four near-identical 90-degree corners joined by long straights and short chutes, with the outside wall right at the edge of the asphalt. Carry speed through the corners or lose it all down the straights.",
            ControlPoints = P(
                (0, 0), (8, 645), (11, 669), (16, 692), (26, 719), (44, 750), (57, 767), (75, 786), (99, 805),
                (118, 817), (144, 828), (165, 835), (195, 840), (256, 840), (317, 839), (378, 838), (413, 836), (435, 832),
                (462, 822), (482, 812), (502, 799), (523, 781), (546, 757), (559, 739), (566, 726), (575, 706), (582, 684),
                (587, 662), (588, 640), (588, 579), (587, 518), (586, 458), (586, 397), (585, 336), (584, 275), (583, 214),
                (582, 154), (581, 93), (580, 32), (579, -29), (579, -90), (578, -151), (577, -190), (574, -213), (567, -241),
                (559, -261), (548, -281), (534, -301), (516, -321), (499, -336), (481, -349), (460, -361), (437, -371), (412, -377),
                (389, -380), (367, -380), (306, -380), (245, -379), (194, -379), (172, -377), (142, -369), (114, -358), (90, -345),
                (67, -326), (50, -310), (35, -290), (18, -261), (9, -240), (3, -219), (-1, -197), (-2, -136), (-1, -75),
                (0, -14)),
            Width = 20,
            GrassColor = Color.FromRgb(68, 132, 60), SceneryColor = Color.FromRgb(120, 120, 128),
            Scenery = SceneryKind.Buildings, FuelBurn = 0.79, RaceSpeed = 66, PitSide = -1, OuterWall = true, WallMargin = 0
        },
        new()
        {
            Name = "Japan",
            Description = "Traced from the real figure-of-eight classic (scaled down): fast first corners, the snaking S-curves, the hairpin, the long Spoon, a bridge over the track and the flat-out 130R into the final chicane.",
            ControlPoints = P(
                (0, 0), (346, 417), (356, 430), (367, 451), (370, 474), (363, 504), (355, 527), (348, 539), (340, 546),
                (328, 552), (311, 554), (295, 551), (277, 537), (264, 517), (231, 466), (215, 441), (201, 422), (192, 414),
                (177, 406), (141, 403), (118, 399), (99, 386), (87, 366), (72, 315), (66, 299), (56, 285), (37, 272),
                (13, 266), (-18, 265), (-29, 264), (-40, 262), (-58, 252), (-66, 245), (-79, 230), (-83, 220), (-86, 209),
                (-85, 190), (-67, 139), (-63, 127), (-61, 109), (-65, 90), (-75, 74), (-88, 61), (-113, 48), (-137, 37),
                (-160, 31), (-194, 28), (-217, 29), (-228, 31), (-264, 45), (-287, 58), (-306, 72), (-323, 90), (-363, 137),
                (-395, 176), (-404, 183), (-464, 190), (-506, 193), (-517, 193), (-526, 188), (-541, 129), (-552, 70), (-564, 10),
                (-571, -27), (-573, -50), (-572, -61), (-558, -94), (-542, -131), (-539, -142), (-543, -152), (-552, -158), (-562, -157),
                (-594, -113), (-625, -63), (-641, -43), (-658, -27), (-666, -20), (-677, -17), (-693, -22), (-703, -24), (-713, -20),
                (-722, -11), (-731, -5), (-753, 1), (-777, 0), (-800, -3), (-823, -8), (-849, -17), (-871, -25), (-893, -35),
                (-918, -51), (-936, -65), (-953, -83), (-967, -102), (-982, -128), (-1006, -183), (-1026, -229), (-1041, -247), (-1062, -257),
                (-1074, -259), (-1097, -257), (-1122, -252), (-1142, -244), (-1150, -237), (-1156, -228), (-1161, -215), (-1161, -198), (-1156, -181),
                (-1135, -152), (-1108, -129), (-1085, -111), (-1053, -88), (-1020, -67), (-990, -48), (-961, -33), (-931, -19), (-887, 0),
                (-829, 21), (-772, 41), (-715, 61), (-657, 81), (-600, 101), (-542, 122), (-520, 129), (-506, 131), (-495, 130),
                (-462, 121), (-431, 108), (-405, 93), (-386, 80), (-341, 39), (-296, -2), (-279, -18), (-260, -33), (-218, -55),
                (-207, -59), (-197, -59), (-186, -50), (-176, -45), (-155, -54), (-143, -59), (-120, -61), (-94, -58), (-71, -52),
                (-47, -40), (-28, -27)),
            HasBridge = true,
            GrassColor = Color.FromRgb(62, 128, 56), SceneryColor = Color.FromRgb(40, 95, 45),
            Scenery = SceneryKind.Trees, FuelBurn = 0.70, RaceSpeed = 46, PitSide = 1
        },
        new()
        {
            Name = "Spain",
            Description = "Traced from the real Catalan test track (scaled down): the long main straight into the right-left first corners, the long fast right, the hairpin, the sweeping middle sector and the twisty final sector back onto the straight.",
            ControlPoints = P(
                (0, 0), (-227, 357), (-259, 408), (-291, 459), (-323, 509), (-355, 560), (-387, 611), (-399, 630), (-409, 641),
                (-418, 646), (-430, 646), (-440, 643), (-459, 631), (-470, 626), (-492, 625), (-503, 628), (-551, 662), (-570, 675),
                (-592, 681), (-614, 682), (-636, 678), (-648, 672), (-665, 657), (-679, 640), (-690, 613), (-693, 591), (-693, 569),
                (-689, 547), (-682, 525), (-671, 500), (-639, 450), (-607, 399), (-578, 352), (-572, 343), (-560, 334), (-545, 330),
                (-527, 333), (-509, 345), (-496, 364), (-491, 386), (-492, 408), (-499, 430), (-531, 481), (-563, 531), (-575, 550),
                (-578, 560), (-578, 571), (-573, 580), (-565, 587), (-555, 590), (-545, 589), (-490, 565), (-446, 545), (-418, 528),
                (-399, 511), (-385, 494), (-352, 443), (-344, 429), (-340, 419), (-343, 404), (-349, 396), (-371, 381), (-388, 366),
                (-414, 312), (-438, 257), (-448, 234), (-454, 212), (-453, 190), (-449, 180), (-437, 161), (-420, 146), (-367, 119),
                (-313, 92), (-260, 65), (-206, 38), (-153, 11), (-99, -17), (-90, -22), (-84, -31), (-84, -41), (-91, -48),
                (-120, -55), (-157, -64), (-173, -66), (-183, -62), (-200, -48), (-211, -41), (-223, -37), (-233, -36), (-249, -41),
                (-261, -50), (-267, -58), (-271, -68), (-273, -78), (-270, -96), (-265, -105), (-219, -144), (-176, -179), (-167, -184),
                (-157, -184), (-108, -149), (-91, -136), (-81, -133), (-72, -137), (-65, -145), (-55, -149), (-6, -121), (12, -107),
                (23, -87), (27, -65), (24, -43), (15, -23)),
            Width = 17,
            GrassColor = Color.FromRgb(170, 160, 90), SceneryColor = Color.FromRgb(120, 110, 60),
            Scenery = SceneryKind.Rocks, FuelBurn = 0.69, RaceSpeed = 42, PitSide = 1,
            // The wall on the inside goes on along the whole main straight, up to turn 1.
            WallBeforePits = 195, WallAfterPits = 560
        },
        new()
        {
            Name = "Canada",
            Description = "Traced from the real island circuit (scaled down): the left-right first corners, the run along the rowing basin, the hairpin, the very long back straight and the final chicane with its famous wall. Walls close, brakes hot.",
            ControlPoints = P(
                (0, 0), (66, 311), (69, 336), (70, 359), (69, 381), (62, 441), (59, 463), (59, 474), (64, 483),
                (88, 496), (97, 501), (103, 509), (105, 519), (101, 529), (94, 536), (84, 540), (62, 540), (6, 523),
                (-15, 514), (-35, 503), (-81, 466), (-123, 429), (-130, 421), (-133, 411), (-128, 389), (-127, 379), (-129, 369),
                (-166, 322), (-184, 298), (-200, 282), (-219, 270), (-235, 254), (-245, 234), (-251, 213), (-253, 153), (-252, 97),
                (-253, 85), (-256, 76), (-264, 69), (-274, 66), (-295, 70), (-305, 70), (-325, 59), (-339, 42), (-347, 21),
                (-356, -39), (-359, -99), (-361, -159), (-358, -219), (-351, -278), (-337, -336), (-321, -394), (-315, -413), (-308, -421),
                (-287, -426), (-277, -430), (-262, -446), (-242, -503), (-227, -561), (-216, -620), (-208, -679), (-206, -739), (-208, -762),
                (-205, -772), (-197, -778), (-187, -778), (-179, -771), (-154, -717), (-133, -661), (-111, -605), (-91, -550), (-77, -491),
                (-66, -432), (-53, -374), (-40, -315), (-28, -256), (-15, -198), (-3, -139), (9, -80), (16, -48), (17, -37),
                (13, -28), (5, -22), (-1, -13)),
            Width = 15,
            GrassColor = Color.FromRgb(70, 128, 62), SceneryColor = Color.FromRgb(38, 90, 44),
            Scenery = SceneryKind.Trees, FuelBurn = 0.72, RaceSpeed = 44, PitSide = -1,
            // As on the real circuit: straight on at the final chicane, past the inside of turn 1 and out after the turn 2 hairpin.
            PitEntryBefore = 192, PitExitAfter = 510, PitShortcuts = [(-192, -105, []), (215, 412, [])],
            // The outside of the hairpin: a wide asphalt area, the wall far behind it.
            RunOffs = [(-1, [(-1026, 0), (-1008, 5), (-990, 15), (-976, 20.5), (-968, 23.5), (-957, 25.5), (-952, 19), (-946, 11.5), (-940, 5.5), (-932, 2.8), (-920, 0)])],
            // The real barriers (OpenStreetMap, tools/tracks/walls.py); open at turns 1 and 2, the hairpin and in the run-offs.
            WallSections =
            [
                (-1, [(-1304, 10.5), (-1280, 2.5), (-1024, 2.5)]),
                (-1, [(-976, 21), (-968, 24), (-957, 26), (-952, 19.5), (-946, 12), (-940, 6), (-932, 3.3), (-920, 2.5), (-742, 2.5), (-740, 6.7), (-732, 6.7), (-704, 2.5), (-200, 2.5)]),
                (-1, [(536, 11.1), (560, 3.1), (702, 2.5), (706, 4.4), (710, 8.5), (752, 8.8), (772, 2.5), (1004, 2.5), (1006, 4), (1056, 2.7)]),
                (-1, [(1158, 14.4), (1182, 6.4), (1204, 2.5), (1654, 2.5), (1666, 4.6)]),
                (1, [(-1482, 12.1), (-1458, 4.1), (-1424, 2.5), (-1386, 2.5)]),
                (1, [(-1352, 6.4), (-1330, 4.7), (-1324, 6.4), (-1316, 6.4), (-1302, 2.5), (-948, 2.5), (-922, 6), (-888, 3.5), (-842, 3.8), (-828, 2.8), (-652, 2.5), (-642, 4.6), (-578, 2.6), (-500, 3), (-498, 5.3), (-490, 5.3), (-468, 2.5), (-180, 2.5), (-172, 4.5), (-152, 4.7), (-120, 3.7), (-114, 2.5), (40, 2.5), (168, 3), (188, 3.9), (222, 7.9)]),
                (1, [(270, 15.8), (294, 7.8), (328, 5.8), (352, 6)]),
                (1, [(438, 10.5), (462, 2.5), (562, 2.5), (564, 4.1), (604, 4.8), (704, 2.5), (742, 2.5), (756, 3.8), (766, 2.5), (1066, 2.5)])
            ]
        },
        new()
        {
            Name = "Austria",
            Description = "Traced from the real hillside track (scaled down): a short, fast lap - climb to the tight first corner, the long uphill straight to the hairpin, another long straight, then the fast downhill rights back to the line. Few corners, lots of slipstream.",
            ControlPoints = P(
                (0, 0), (-454, 124), (-468, 128), (-479, 126), (-497, 98), (-510, 78), (-546, 29), (-582, -20), (-616, -69),
                (-643, -117), (-670, -172), (-696, -227), (-720, -277), (-731, -297), (-758, -335), (-799, -379), (-842, -423), (-878, -459),
                (-885, -467), (-889, -478), (-884, -488), (-845, -497), (-820, -499), (-785, -500), (-748, -500), (-706, -497), (-647, -487),
                (-587, -476), (-527, -464), (-486, -457), (-456, -452), (-424, -449), (-363, -446), (-303, -443), (-279, -442), (-268, -441),
                (-258, -435), (-254, -424), (-255, -413), (-265, -393), (-278, -376), (-294, -359), (-312, -346), (-333, -335), (-354, -327),
                (-376, -322), (-400, -320), (-422, -322), (-482, -332), (-541, -341), (-563, -342), (-580, -337), (-591, -331), (-607, -316),
                (-617, -296), (-619, -277), (-614, -255), (-585, -201), (-554, -149), (-540, -132), (-520, -121), (-508, -119), (-497, -118),
                (-476, -123), (-465, -129), (-449, -144), (-435, -162), (-424, -174), (-406, -187), (-384, -199), (-363, -207), (-341, -212),
                (-319, -213), (-258, -214), (-197, -214), (-136, -216), (-75, -217), (-15, -219), (17, -220), (29, -219), (39, -216),
                (52, -209), (63, -200), (71, -186), (89, -128), (106, -70), (107, -59), (102, -49), (79, -33), (55, -21),
                (33, -12)),
            Width = 17,
            GrassColor = Color.FromRgb(64, 134, 60), SceneryColor = Color.FromRgb(36, 92, 42),
            Scenery = SceneryKind.Trees, FuelBurn = 0.74, RaceSpeed = 48, PitSide = 1
        },
        new()
        {
            Name = "Mexico",
            Description = "Traced from the real high-altitude park circuit (scaled down): a huge main straight into the first chicane, the flowing esses, then the stadium section with the slow corners and the long final curve onto the straight.",
            ControlPoints = P(
                (0, 0), (537, 70), (571, 73), (631, 81), (690, 90), (750, 98), (809, 106), (837, 110), (897, 120),
                (922, 124), (944, 129), (954, 132), (959, 141), (954, 184), (954, 194), (959, 203), (978, 214), (986, 221),
                (984, 249), (980, 271), (967, 308), (949, 344), (918, 396), (887, 447), (856, 498), (825, 550), (793, 601),
                (781, 620), (750, 664), (745, 673), (747, 683), (767, 698), (776, 704), (781, 713), (779, 723), (732, 760),
                (716, 771), (706, 773), (696, 769), (689, 761), (695, 702), (703, 642), (710, 583), (716, 543), (716, 532),
                (713, 523), (671, 494), (654, 480), (643, 460), (635, 439), (620, 423), (600, 412), (541, 402), (507, 398),
                (491, 395), (482, 390), (475, 382), (465, 347), (457, 330), (440, 315), (387, 287), (367, 276), (347, 266),
                (324, 259), (265, 250), (205, 241), (146, 233), (87, 224), (63, 221), (53, 218), (47, 209), (43, 149),
                (41, 125), (37, 103), (32, 94), (23, 90), (13, 93), (3, 104), (-5, 110), (-15, 110), (-32, 103),
                (-78, 96), (-88, 94), (-96, 88), (-98, 78), (-92, 57), (-81, 37), (-66, 20), (-48, 7), (-27, 0)),
            Width = 17,
            GrassColor = Color.FromRgb(96, 124, 70), SceneryColor = Color.FromRgb(150, 140, 125),
            Scenery = SceneryKind.Buildings, FuelBurn = 0.72, RaceSpeed = 43, PitSide = 1
        },
        new()
        {
            Name = "Abu Dhabi",
            Description = "Traced from the real marina circuit (scaled down): the first-corner left, the long straight to the hairpin, the second long straight, then the hotel and marina section of slow corners back to the line.",
            ControlPoints = P(
                (0, 0), (230, 173), (249, 185), (278, 199), (332, 223), (387, 247), (409, 254), (428, 253), (447, 241),
                (459, 222), (463, 200), (460, 178), (449, 159), (431, 145), (410, 138), (350, 133), (290, 129), (268, 127),
                (247, 123), (197, 91), (176, 78), (168, 71), (162, 63), (148, 5), (144, -14), (145, -25), (152, -31),
                (207, -40), (217, -43), (225, -50), (230, -59), (231, -90), (230, -114), (228, -125), (223, -133), (201, -140),
                (179, -141), (120, -134), (60, -125), (38, -123), (26, -124), (4, -130), (-4, -136), (-34, -188), (-57, -225),
                (-64, -246), (-65, -261), (-62, -272), (-56, -279), (4, -289), (63, -297), (122, -306), (182, -314), (241, -323),
                (301, -331), (330, -335), (340, -338), (350, -349), (354, -359), (341, -418), (327, -476), (322, -500), (318, -512),
                (303, -529), (246, -548), (225, -557), (207, -570), (192, -586), (180, -602), (174, -624), (173, -646), (187, -703),
                (193, -724), (197, -751), (199, -778), (198, -805), (191, -865), (184, -924), (176, -984), (173, -1006), (169, -1016),
                (160, -1024), (151, -1029), (140, -1029), (131, -1025), (124, -1017), (110, -979), (97, -926), (78, -869), (59, -812),
                (40, -755), (21, -699), (2, -642), (-18, -585), (-37, -528), (-56, -471), (-63, -450), (-79, -392), (-98, -335),
                (-117, -278), (-136, -221), (-141, -205), (-141, -195), (-134, -187), (-124, -185), (-108, -187), (-98, -185), (-91, -178),
                (-82, -146), (-66, -88), (-45, -50), (-32, -32), (-15, -14)),
            Width = 17,
            GrassColor = Color.FromRgb(196, 176, 128), SceneryColor = Color.FromRgb(150, 132, 96),
            Scenery = SceneryKind.Buildings, FuelBurn = 0.71, RaceSpeed = 44, PitSide = 1
        },
        new()
        {
            Name = "Derby",
            Description = "A figure eight with a crossing at ground level - no bridge. Time your arrival at the junction " +
                          "or someone gets T-boned.",
            ControlPoints = Scale(0.5625,
                (400, -400), (1100, -400),                         // main straight
                (1260, -350), (1310, -220), (1240, -90), (1060, 20), // east loop (right-handers)
                (700, 50), (-350, -30),                            // back across the junction
                (-650, -60), (-800, 20), (-790, 170), (-640, 270), // west loop (left-handers)
                (-300, 300), (250, -250)),                         // diagonal through the junction
            HasLevelCrossing = true,
            GrassColor = Color.FromRgb(120, 105, 75), SceneryColor = Color.FromRgb(90, 90, 95),
            Scenery = SceneryKind.Buildings, FuelBurn = 0.79, RaceSpeed = 57, PitSide = 1, WallMargin = 2.5,
            PitEntryBefore = 310 // on the diagonal after the junction, before the last corner
        },
    };
}
