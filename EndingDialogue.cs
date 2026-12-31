using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private bool InObservationRoom
    {
        get
        {
            Vector2 position=body.transform.position;
            Vector2 min=At(464,240), max=At(848,56);
            return position.x>=min.x && position.x<max.x && position.y>=min.y && position.y<=max.y;
        }
    }
    private bool Present => !PauseHandler.paused && !MinigameBase.main.currentMinigame && InObservationRoom;

    private static IEnumerator Delay(float seconds)
    {
        while(seconds>0)
        {
            yield return null;
            if(!PauseHandler.paused) seconds-=Time.unscaledDeltaTime;
        }
    }
    private IEnumerator PreparePrompt()
    {
        while(!Present)yield return null;
        if(player.woundView.activeSelf)player.ToggleWoundView(false);
        if(player.craftingPanel.activeSelf)player.OpenCraftScreen();
        body.moveDir=Vector2.zero;
    }
    private IEnumerator Conversation()
    {
        float elapsed=0;
        while(elapsed<1)
        {
            yield return null;
            if(!PauseHandler.paused)elapsed=Present?elapsed+Time.unscaledDeltaTime:0;
        }
        Lit=true;relay.Play();
        yield return Delay(.7f);
        yield return Lines("greeting");
        while(Name.Length==0)
        {
            yield return PreparePrompt();
            EndingPrompt.AskName(value=>Name=value);
            do {yield return null;} while(EndingPrompt.Open);
        }
        yield return Lines("main");
        if(items)yield return Lines("items");
        if(eligible)
        {
            yield return Lines("offer");
            bool answered=false;
            while(!answered)
            {
                yield return PreparePrompt();
                EndingPrompt.Choice(value=>{Accepted=value;answered=true;});
                do {yield return null;} while(EndingPrompt.Open);
            }
            yield return Lines(Accepted?"accept":"reject");
        }
        if(!Accepted)yield return Lines("farewell");
        yield return Delay(.8f);
        Lit=false;relay.Play();
        yield return Delay(1.7f);
        Released=true;
    }

    private static readonly Dictionary<string, float[]> Pauses = new()
    {
        ["greeting"] = new[] { 0.25f, 0.5f, 0.5f },
        ["main"] = new[] { 0.25f, 0.25f, 0.25f, 0.5f, 0.5f, 0.5f, 0.25f, 0.5f, 0.25f, 0.25f, 0.5f, 0.25f, 0.5f, 0.25f, 0.25f, 0.25f, 0.5f, 0.25f, 0.5f, 0.25f, 0.5f, 0.25f, 0.25f },
        ["items"] = new[] { 0.25f },
        ["farewell"] = new[] { 0.5f, 0.5f },
        ["offer"] = new[] { 0.25f, 0.25f, 0.5f, 0.25f, 0.5f, 0.25f, 0.5f, 0.25f, 0.5f, 0.25f },
        ["accept"] = new[] { 0.5f, 0.25f, 0.25f },
        ["reject"] = new[] { 0.5f },
        ["interrupt"] = new[] { 0.5f },
    };

    private IEnumerator Lines(string key)
    {
        int line=0, pauseIndex=0;
        foreach(var text in StoryText.Alexia[key])
        {
            while(!Present)yield return null;
            if(key=="greeting" && line==2)movement=0;
            bool interruptible=key!="interrupt" && (key!="greeting" || line>=2);
            int start=pauseIndex;
            pauseIndex+=text.Split(new[]{"{pause}"},System.StringSplitOptions.None).Length-1;
            var reader=Say(text, Pauses[key], start);
            while(reader.MoveNext())
            {
                if(interruptible && !Interrupted && movement>29 && Present)
                {
                    Interrupted=true;
                    yield return Lines("interrupt");
                    while(!Present)yield return null;
                    yield return Say(text, Pauses[key], start);
                    break;
                }
                yield return reader.Current;
            }
            line++;
        }
    }

    private bool speaking;
    internal void PreventIdleSit()
    {
        if (!speaking || !InObservationRoom) return;
        if (body.idleTime > 12f)
        {
            var torso = body.bodyAnimator.GetCurrentAnimatorClipInfo(0);
            if (torso.Length > 0 && torso[0].clip.name == "ExperimentSit")
            {
                body.bodyAnimator.Play("Grounded");
                body.standLerpTime = 0;
            }
            var arms = body.armsAnimator.GetCurrentAnimatorClipInfo(0);
            if (arms.Length > 0 && arms[0].clip.name == "ArmsSit") body.armsAnimator.Play("Grounded");
        }
        body.idleTime = 0;
    }
    private IEnumerator Say(string text, float[] delays, int nextPause)
    {
        speaking = true;
        speech.text="";
        var visible=new System.Text.StringBuilder();
        var pauses=new Dictionary<int,float>();
        for(int i=0;i<text.Length;i++)
        {
            if(text.IndexOf("{pause}",i,System.StringComparison.Ordinal)==i)
            {
                pauses[visible.Length]=delays[nextPause++];
                i+=6;
            }
            else if(text.IndexOf("{name}",i,System.StringComparison.Ordinal)==i){visible.Append(Name);i+=5;}
            else visible.Append(text[i]);
        }
        string full=visible.ToString();
        int count=0;
        float due=0;
        for(int i=0;i<=full.Length;)
        {
            if(pauses.TryGetValue(i,out float pause))due+=pause;
            while(due>0 || PauseHandler.paused)
            {
                yield return null;
                if(!PauseHandler.paused)due-=Time.unscaledDeltaTime;
            }
            if(i==full.Length)break;
            string next=StringInfo.GetNextTextElement(full,i);
            speech.text+=next;
            if(voice.clip)voice.PlayOneShot(voice.clip,.75f);
            i+=next.Length;
            count++;
            due=Mathf.Max(.04f,due+.055f);
        }
        yield return Delay(1.55f+count*.025f);
        speaking = false;
        speech.text="";
        yield return Delay(.32f);
    }
}
