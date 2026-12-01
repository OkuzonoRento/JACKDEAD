/// <summary>人体賭博で賭ける体の部位</summary>
public enum BodyPart { RightArm, LeftArm, RightLeg, LeftLeg, RightEye, LeftEye, RightEar, LeftEar }

/// <summary>部位の状態。Repaired は病院で直したあと（小さい後遺症が残る）</summary>
public enum PartState { Healthy = 0, Lost = 1, Repaired = 2 }

/// <summary>
/// 体の状態を1つの整数にまとめた形（部位ごとに2ビット）。セーブと通信は、この整数をそのまま使う。0 は全部そろった体
/// </summary>
public static class BodyCode
{
    public const int PartCount = 8;

    public static PartState Get(int code, BodyPart part) => (PartState)((code >> ((int)part * 2)) & 3);

    public static int Set(int code, BodyPart part, PartState state)
    {
        int shift = (int)part * 2;
        return (code & ~(3 << shift)) | ((int)state << shift);
    }

    /// <summary>2つの部位（左右）のうち、その状態の数（0〜2）</summary>
    public static int Count(int code, BodyPart right, BodyPart left, PartState state)
    {
        return (Get(code, right) == state ? 1 : 0) + (Get(code, left) == state ? 1 : 0);
    }

    public static string Name(BodyPart part)
    {
        switch (part)
        {
            case BodyPart.RightArm: return Localization.T("右腕", "R ARM");
            case BodyPart.LeftArm: return Localization.T("左腕", "L ARM");
            case BodyPart.RightLeg: return Localization.T("右脚", "R LEG");
            case BodyPart.LeftLeg: return Localization.T("左脚", "L LEG");
            case BodyPart.RightEye: return Localization.T("右目", "R EYE");
            case BodyPart.LeftEye: return Localization.T("左目", "L EYE");
            case BodyPart.RightEar: return Localization.T("右耳", "R EAR");
            default: return Localization.T("左耳", "L EAR");
        }
    }
}
