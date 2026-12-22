namespace RobotWin.Studio.Shell
{
    /// <summary>[sekil-adlari] A body's basic shape as the scene tree and the inspector name it, in the language: "box" is a world file's word.</summary>
    internal static class ShapeNames
    {
        public static string Of(string shape) => Lang.T(shape switch
        {
            "box" => "Kutu",
            "cylinder" => "Silindir",
            "sphere" => "Küre",
            "wheel" => "Tekerlek",
            "plate" => "Plaka",
            "wing" => "Kanat",
            "tube" => "Boru",
            "cone" => "Koni",
            "shell" => "Kabuk",
            "caster" => "Sarhoş teker",
            "mesh" => "Ağ",
            _ => shape
        });
    }
}
