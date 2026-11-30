using UnityEngine;

public static class CountdownInks {
    public readonly struct Ramp {
        public readonly Color32 Top, Middle, Bottom;
        public Ramp(uint top, uint middle, uint bottom) {
            Top = RGB(top); Middle = RGB(middle); Bottom = RGB(bottom);
        }
        static Color32 RGB(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        public Ramp(Color color) { Top = Middle = Bottom = color; }
    }
    public sealed class Pair {
        public readonly string Name;
        public readonly Ramp Step, Bank;
        public Pair(string name, Ramp step, Ramp bank) { Name = name; Step = step; Bank = bank; }
    }
    public static readonly Pair[] Choices = {
        new Pair("银白琥珀", new Ramp(0xFFFFFF,0xF0EBE4,0xAAA9AD), new Ramp(0xFFF5C5,0xFFDC83,0xDD9447)),
        new Pair("象牙鎏金", new Ramp(0xFFF9DA,0xFFEABC,0xD8B47D), new Ramp(0xFFF2A2,0xFFCD5B,0xD38331)),
        new Pair("樱白玫瑰", new Ramp(0xFFFCFB,0xFFE4E4,0xDEA7AE), new Ramp(0xFFE7DA,0xF5AFA7,0xDC7883)),
        new Pair("月白藤紫", new Ramp(0xFFFFFF,0xEBE7F8,0xACA2CA), new Ramp(0xF8E9FF,0xDEB9F0,0xA383CF)),
        new Pair("霜白青瓷", new Ramp(0xFAFFFD,0xDDEFE9,0x9FBEB8), new Ramp(0xE5FFF6,0x9DDBCB,0x60A89F)),
        new Pair("冰白天青", new Ramp(0xFFFFFF,0xE4F1FB,0xACBCCA), new Ramp(0xE7FAFF,0xA9DDF8,0x6C9FCA))
    };
    public static readonly Pair Warning = new Pair("警示",new Ramp(0xFFE9E1,0xFFABA0,0xE56665),new Ramp(0xFFE1CD,0xFF9984,0xDE514F));
}

