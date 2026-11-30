using UnityEngine;

/// <summary>
/// Renders authentic white chalk crease lines on the pitch strictly conforming
/// to MCC Law 7 (The Creases) and Appendix C.
/// - Bowling Crease (2.64m / 8ft 8in)
/// - Popping Crease (1.22m / 4ft in front of bowling crease, 3.66m wide)
/// - Return Creases (2.44m / 8ft behind popping crease at 1.32m / 4ft 4in either side)
/// - Official Wide Guidelines (0.89m / 35in from middle stump)
/// </summary>
public class PitchCreaseVisualizer : MonoBehaviour
{
    public static void CreateCreases(Vector3 strikerWicketPos, Vector3 bowlerWicketPos)
    {
        var existing = GameObject.Find("MCC_Crease_Markings");
        if (existing != null) Object.Destroy(existing);

        var root = new GameObject("MCC_Crease_Markings");

        Vector3 pitchDir = (strikerWicketPos - bowlerWicketPos);
        pitchDir.y = 0f;
        pitchDir.Normalize();

        Vector3 lateralDir = Vector3.Cross(Vector3.up, pitchDir).normalized;

        Material lineMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        lineMat.color = new Color(0.96f, 0.96f, 0.94f, 0.92f); // realistic white turf chalk

        // Build striker end crease complex
        BuildEndCrease(root.transform, strikerWicketPos, pitchDir, lateralDir, lineMat, true);

        // Build bowler end crease complex
        BuildEndCrease(root.transform, bowlerWicketPos, -pitchDir, -lateralDir, lineMat, false);
    }

    static void BuildEndCrease(Transform parent, Vector3 wicketPos, Vector3 facingBowlerDir, Vector3 lateralDir, Material mat, bool isStrikerEnd)
    {
        float yPos = 0.02f; // resting just slightly above ground to prevent z-fighting
        float lineWidth = 0.065f; // ~2.5 inches wide chalk line

        // 1. Bowling Crease (through the stumps, 2.64m long)
        CreateChalkLine(parent, wicketPos, lateralDir, 2.64f, lineWidth, yPos, mat, "BowlingCrease");

        // 2. Popping Crease (1.22m in front, 3.66m minimum width)
        Vector3 poppingCenter = wicketPos - facingBowlerDir * 1.22f;
        CreateChalkLine(parent, poppingCenter, lateralDir, 3.66f, lineWidth, yPos, mat, "PoppingCrease");

        // 3. Return Creases (at 1.32m each side, extending back from popping crease)
        Vector3 leftSide = poppingCenter - lateralDir * 1.32f + facingBowlerDir * 1.22f;
        Vector3 rightSide = poppingCenter + lateralDir * 1.32f + facingBowlerDir * 1.22f;
        CreateChalkLine(parent, leftSide, facingBowlerDir, 2.44f, lineWidth, yPos, mat, "ReturnCrease_Left");
        CreateChalkLine(parent, rightSide, facingBowlerDir, 2.44f, lineWidth, yPos, mat, "ReturnCrease_Right");

        // 4. Official One-Day / T20 Wide Guidelines (0.89m from middle stump)
        if (isStrikerEnd)
        {
            Vector3 offWidePos = poppingCenter + lateralDir * 0.89f + facingBowlerDir * 0.61f;
            Vector3 legWidePos = poppingCenter - lateralDir * 0.35f + facingBowlerDir * 0.61f;
            CreateChalkLine(parent, offWidePos, facingBowlerDir, 1.22f, lineWidth * 0.75f, yPos, mat, "Offside_WideLine");
            CreateChalkLine(parent, legWidePos, facingBowlerDir, 1.22f, lineWidth * 0.75f, yPos, mat, "Legside_WideLine");
        }
    }

    static void CreateChalkLine(Transform parent, Vector3 center, Vector3 direction, float length, float width, float y, Material mat, string name)
    {
        var line = GameObject.CreatePrimitive(PrimitiveType.Quad);
        line.name = name;
        line.transform.SetParent(parent, false);

        center.y = y;
        line.transform.position = center;
        line.transform.rotation = Quaternion.LookRotation(Vector3.down, direction);
        line.transform.localScale = new Vector3(width, length, 1f);

        line.GetComponent<Renderer>().sharedMaterial = mat;
        var col = line.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);
    }
}

