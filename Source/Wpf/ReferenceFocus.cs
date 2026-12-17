namespace PinPure;

internal enum ReferenceFocus { None, Poses, Angles, Composition, Intense }

internal static class ReferenceFilters
{
    private static readonly string[] Gestures =
        ["dynamic_pose", "action_pose", "contrapposto", "fighting_stance", "high_kick", "handstand"];
    private static readonly string[] Movement = ["jumping", "kicking", "running", "dancing", "lunging"];
    private static readonly string[] RoughContact =
        ["grappling", "wrestling", "pinning", "pinned_down", "against_wall", "grabbing_from_behind", "rough_sex"];
    private static readonly string[] ExtremePoses =
        ["contortion", "backbend", "standing_split", "splits", "leg_hold", "full_nelson", "mating_press", "piledriver"];
    private static readonly string[] Intense = ["rough", "rough_sex", "hardcore"];
    private static readonly string[] PartnerPoses =
        ["spooning", "straddling", "sitting_on_lap", "lying_on_another", "missionary", "embracing", "hugging", "cuddling"];
    private static readonly string[] Intimacy = ["sex", "making_love", "kissing"];
    private static readonly string[] DramaticAngles =
        ["foreshortening", "dutch_angle", "fisheye", "extreme_perspective", "bird's-eye_view", "worm's-eye_view"];
    private static readonly string[] Viewpoints = ["from_above", "from_below"];
    private static readonly string[] Lighting = ["silhouette", "backlighting", "rim_lighting", "chiaroscuro"];
    private static readonly string[] Setting = ["scenery", "landscape", "cityscape", "detailed_background"];
    private static readonly string[] Framing = ["wide_shot", "symmetry", "vanishing_point", "frame_within_a_frame"];
    private static readonly string[] MultiPanel =
        ["comic", "4koma", "multiple_views", "reference_sheet", "character_sheet", "expression_chart", "collage"];
    private static readonly string[] TightCrops = ["close-up", "close_up", "portrait"];

    // Keep API searches broad enough to find candidates. Check combinations locally in every feed mode.
    private static string AnyOf(string[] terms) => "( " + string.Join(" ~ ", terms) + " )";
    // A broad subject tag alone doesn't describe a pose. Search for specific two-person gestures instead.
    private static readonly string PoseQuery = AnyOf([.. Gestures, .. Movement, .. PartnerPoses]);
    private static readonly string IntenseQuery = AnyOf([.. RoughContact, .. ExtremePoses, "rough", "hardcore"]);
    private static readonly string AngleQuery = AnyOf([.. DramaticAngles, .. Viewpoints, "perspective"]);
    private static readonly string CompositionQuery =
        AnyOf([.. Gestures, .. Movement, .. PartnerPoses, .. Intimacy, "full_body", .. Setting]) + " " +
        AnyOf([.. DramaticAngles, .. Viewpoints, .. Lighting, .. Framing, "perspective"]);

    public static string SearchGroup(this ReferenceFocus focus) => focus switch
    {
        ReferenceFocus.Poses => PoseQuery,
        ReferenceFocus.Intense => IntenseQuery,
        ReferenceFocus.Angles => AngleQuery,
        ReferenceFocus.Composition => CompositionQuery,
        _ => ""
    };

    // A zero score rejects the candidate. Score independent visual cues once, even with synonymous tags.
    internal static int Match(ReferenceFocus focus, Artwork item)
    {
        if (focus == ReferenceFocus.None) return 1;
        if (string.IsNullOrWhiteSpace(item.Tags)) return 0;
        var tags = item.Tags.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tags.Overlaps(MultiPanel)) return 0;

        bool full = tags.Contains("full_body");
        bool gesture = tags.Overlaps(Gestures);
        bool moving = tags.Overlaps(Movement);
        bool partnerPose = tags.Overlaps(PartnerPoses);
        bool intimate = tags.Overlaps(Intimacy);
        bool interaction = partnerPose || intimate;
        bool dramatic = tags.Overlaps(DramaticAngles);
        bool viewpoint = tags.Overlaps(Viewpoints);
        bool perspective = tags.Contains("perspective");
        bool light = tags.Overlaps(Lighting);
        bool scene = tags.Overlaps(Setting) && !tags.Contains("simple_background");
        bool frame = tags.Overlaps(Framing);
        bool action = gesture || partnerPose || (moving && full);

        switch (focus)
        {
            case ReferenceFocus.Intense:
                bool specific = tags.Overlaps(RoughContact) || tags.Overlaps(ExtremePoses);
                bool generic = tags.Overlaps(Intense);
                if (!specific && !(generic && (action || full || interaction))) return 0;
                if (!full && tags.Overlaps(TightCrops)) return 0;
                return 1 + (specific ? 4 : 0) + (full ? 3 : 0) + (generic ? 2 : 0) +
                    (interaction ? 2 : 0) + (dramatic || viewpoint ? 2 : 0) + (gesture ? 1 : 0);

            case ReferenceFocus.Poses:
                // A motion label alone may describe an off-screen action or a cropped portrait.
                // Upper-body contact can show a useful paired gesture even without a full-body tag.
                bool partial = tags.Contains("upper_body") || tags.Contains("cropped_legs");
                if (!action || (!full && (tags.Overlaps(TightCrops) || (partial && !partnerPose)))) return 0;
                return 1 + (full ? 4 : 0) + (gesture || partnerPose ? 3 : 0) + (moving ? 2 : 0) +
                    (dramatic ? 2 : 0) + (intimate ? 2 : 0);

            case ReferenceFocus.Angles:
                // Prefer visible depth or camera tilt over a generic perspective tag.
                bool clearView = viewpoint && (full || gesture || interaction || perspective || scene || frame);
                bool depth = perspective && (gesture || partnerPose || frame);
                if (!dramatic && !clearView && !depth) return 0;
                return 1 + (dramatic ? 4 : 0) + (viewpoint ? 3 : 0) + (perspective ? 2 : 0) +
                    (full ? 2 : 0) + (scene ? 1 : 0) + (interaction ? 2 : 0);

            case ReferenceFocus.Composition:
                // Look for a relationship between subject and setting, light, or camera placement.
                bool staged = light || dramatic || frame || viewpoint || perspective;
                bool stagedFigure = full && (light || dramatic || (frame && viewpoint));
                bool stagedPair = intimate && (light || dramatic || frame || viewpoint);
                if (!stagedFigure && !stagedPair && !((scene || action) && staged)) return 0;
                return 1 + (scene ? 4 : 0) + (light ? 4 : 0) + (frame ? 3 : 0) +
                    (action ? 3 : 0) + (dramatic ? 3 : 0) + (viewpoint || perspective ? 1 : 0) +
                    (full ? 1 : 0) + (interaction ? 2 : 0);

            default:
                return 0;
        }
    }

    // Rank only the newly fetched batch. Previously displayed cards must not move.
    internal static ArtworkPage Filter(this ReferenceFocus focus, ArtworkPage page, bool rank)
    {
        if (focus == ReferenceFocus.None) return page;
        var matches = page.Items.Select(item => (Item: item, Score: Match(focus, item))).Where(m => m.Score > 0);
        if (rank) matches = matches.OrderByDescending(m => m.Score);
        return page with { Items = matches.Select(m => m.Item).ToList() };
    }
}
