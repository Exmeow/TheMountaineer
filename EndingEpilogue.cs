using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private TextMeshProUGUI CornerText(WorldGeneration world)
    {
        var label = Instantiate(world.loadingText, blackout!.transform, false);
        label.gameObject.SetActive(true);
        label.raycastTarget = false;
        label.alignment = TextAlignmentOptions.BottomRight;
        var r = label.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(24,16);
        r.offsetMax = new Vector2(-24,-16);
        r.localScale = Vector3.one;
        return label;
    }

    private IEnumerator Epilogue()
    {
        var world = WorldGeneration.world;
        var dark = GlobalDark.main;
        dark.Darken();
        if (!ownsVolume) masterVolume = AudioListener.volume;
        ownsVolume = true;
        BeginEndingMusic();
        float initial = AudioListener.volume;
        float startFade = Time.unscaledTime;
        while (Time.unscaledTime - startFade < 1f)
        {
            float level = Mathf.SmoothStep(1, 0, Time.unscaledTime - startFade);
            AudioListener.volume = initial * level * level;
            if (!dark.IsDarkening()) dark.SetDarkAmount(1);
            yield return null;
        }
        AudioListener.volume = 0;
        yield return new WaitUntil(() => !dark.IsDarkening());
        world.cutsceneActive = true;
        body.forceNoMovement = true;
        body.moveDir = Vector2.zero;
        var curtain = new GameObject("Epilogue", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        curtain.transform.SetParent(player.mainCanvas.transform, false);
        curtain.color = Color.black;
        curtain.rectTransform.anchorMin = Vector2.zero;
        curtain.rectTransform.anchorMax = Vector2.one;
        curtain.rectTransform.sizeDelta = Vector2.zero;
        var previous = ScrollableText.closeType;
        ScrollableText.closeType = ScrollableText.TextCloseType.OnFade;
        foreach (int page in new[] { 0, 1, 2, Accepted ? 4 : 3 })
        {
            ScrollableText.CreateText(StoryText.Epilogue[page], true, null, null);
            var pageSound = player.mainCanvas.transform.GetChild(player.mainCanvas.transform.childCount - 1).GetComponent<AudioSource>();
            pageSound.ignoreListenerVolume = true;
            pageSound.volume *= masterVolume;
            yield return new WaitUntil(() => !ScrollableText.textExists);
        }
        ScrollableText.closeType = previous;
        Destroy(curtain.gameObject);
        BeginBlackout();
        var root = new GameObject("Final CG", typeof(RectTransform)).GetComponent<RectTransform>();
        root.SetParent(blackout!.transform, false);
        string role = body.charType switch { 1 => "milky", 2 => "dune", _ => "exp" };
        var background = Art(Accepted ? "Ending_B" : "Ending_A");
        var size = new Vector2(background.width,background.height);
        if (Accepted) Badge(root, role, background);
        else
        {
            Layer(root, background, 0, 0, size.x, size.y);
            Layer(root, Art("Ending_A_" + role), 0, 0, size.x, size.y);
        }
        var hint = CornerText(world);
        hint.text = StoryText.Get("returnTitle");
        hint.alpha = 0;
        var fade = new GameObject("CG fade", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        fade.transform.SetParent(blackout!.transform, false);
        fade.rectTransform.anchorMin = Vector2.zero;
        fade.rectTransform.anchorMax = Vector2.one;
        fade.rectTransform.sizeDelta = Vector2.zero;
        fade.raycastTarget = false;
        float start = Time.unscaledTime;
        do
        {
            float scale = Mathf.Min(Screen.width/size.x, Screen.height/size.y);
            fade.color = dark.image.color;
            root.sizeDelta = size;
            root.localScale = new Vector3(scale, scale, 1);
            hint.alpha = Mathf.Clamp01(Time.unscaledTime - start - 5f);
            yield return null;
        } while (!Input.GetKeyDown(KeyCode.Escape));
        if (TogetherBridge.IsRunning) TeamEnding.Finish();
        else player.ToMainMenu();
    }

    private static void Position(RectTransform rect, Transform parent, float x, float y, float w, float h)
    {
        rect.SetParent(parent,false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(x,-y);
        rect.sizeDelta = new Vector2(w,h);
    }

    private static RawImage Layer(Transform parent, Texture texture, float x, float y, float w, float h)
    {
        var image = new GameObject(texture.name, typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        Position(image.rectTransform,parent,x,y,w,h);
        return image;
    }

    private void Badge(RectTransform root, string role, Texture2D background)
    {
        var gradient = new Texture2D(1,112,TextureFormat.RGBA32,false) { wrapMode = TextureWrapMode.Clamp };
        assets.Add(gradient);
        for (int y=0; y<112; ++y)
            gradient.SetPixel(0,y,Color.Lerp(new Color32(223,237,243,255),new Color32(135,181,214,255),y/111f));
        gradient.Apply();
        Layer(root,gradient,126,133,96,112);
        var portrait = Art("Ending_B_" + role);
        const float k = 102f / (74 - 2);
        Layer(root,portrait,174 - portrait.width*k/2,245 - (portrait.height-2)*k,portrait.width*k,portrait.height*k);
        Layer(root,background,0,0,562,316);
        var name = Instantiate(WorldGeneration.world.loadingText,root,false);
        name.gameObject.SetActive(true);
        Position(name.rectTransform,root,244,140,172,38);
        name.rectTransform.localScale = Vector3.one;
        name.margin = Vector4.zero;
        name.richText = false;
        name.enableWordWrapping = false;
        name.enableAutoSizing = true;
        name.fontSizeMin = 10;
        name.fontSizeMax = 30;
        name.fontStyle = FontStyles.Bold;
        name.color = new Color32(20,34,57,255);
        name.alignment = TextAlignmentOptions.MidlineLeft;
        name.text = Name;
    }
}
