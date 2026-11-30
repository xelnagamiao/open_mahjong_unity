using System;
using System.Linq;
using UnityEngine;

public static class CountdownAppearance {
    public static readonly string[] FontNames = { "S28 Fira Sans", "S15 Asap" };
    public static readonly string[] ColorNames = CountdownInks.Choices.Select(pair => pair.Name).ToArray();
    const string FontKey = "Countdown.FontStyle", ColorKey = "Countdown.ColorStyle";
    public static int FontIndex { get; private set; } = Mathf.Clamp(PlayerPrefs.GetInt(FontKey,0),0,FontNames.Length-1);
    public static int ColorIndex { get; private set; } = LoadColor();
    public static event Action Changed;

    public static void SetFont(int index) {
        index = Mathf.Clamp(index,0,FontNames.Length-1);
        if (FontIndex == index) return;
        FontIndex = index;
        Save(FontKey,index);
    }
    static int LoadColor() {
        int index = PlayerPrefs.GetInt(ColorKey,0);
        if (index >= 0 && index < ColorNames.Length) return index;
        PlayerPrefs.DeleteKey(ColorKey);
        PlayerPrefs.Save();
        return 0;
    }
    public static void SetColor(int index) {
        if (index < 0 || index >= ColorNames.Length) index = 0;
        if (ColorIndex == index) return;
        ColorIndex = index;
        Save(ColorKey,index);
    }
    static void Save(string key, int index) {
        PlayerPrefs.SetInt(key,index);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }
}
