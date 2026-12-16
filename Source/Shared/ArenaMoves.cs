using UnityEngine;

namespace ShadeDuelistMod
{
    // Only post 0 is a Hearthring opponent. The client and authority use
    // these same timelines for pose keys, cues, turns, travel and contact.
    internal static partial class ShadeMoves
    {
        static readonly MoveDef[] ringMoves=new MoveDef[32];
        internal const float DashLaunch=.46f;
        internal static MoveDef Get(MoveKind kind,bool arena)
        {
            var original=Get(kind);
            if(!arena||original==null||!original.Attack)return original;
            if(ringMoves[(int)kind]!=null)return ringMoves[(int)kind];
            var m=original.ArenaCopy();
            if(kind==MoveKind.Riposte)
            {
                m.Length=.89f;m.LiveFrom=.35f;m.LiveTo=.50f;m.LockAt=.30f;
                m.LungeFrom=.30f;m.LungeTo=.44f;
                m.Sword=new[]{
                    SStart(),S(.23f,V(.28f,1.46f,.02f),V(.13f,.23f,1),Stop|Aim,EaseKind.Smooth),
                    S(.32f,V(.20f,1.38f,.02f),V(-.06f,.02f,1),Stop|Aim,EaseKind.Smooth),
                    S(.43f,V(.10f,1.40f,.57f),V(-.04f,0,1),Stop|Aim,EaseKind.InHard),
                    S(.54f,V(.10f,1.40f,.58f),V(-.04f,0,1),Stop|Aim),SGuard(m.Length)};
                m.Body=new[]{
                    BStart(),B(.23f,27,-5,4,-6,-.055f,0,3,Stop,EaseKind.Smooth),
                    B(.32f,20,0,0,0,-.02f,0,0,Stop,EaseKind.Smooth),
                    B(.43f,-20,10,0,10,-.08f,0,0,Stop,EaseKind.InHard),
                    B(.54f,-18,9,0,8,-.07f,0,0,Stop),BGuard(m.Length)};
                m.Shield=new[]{HStart(),H(.25f,.88f,V(-.38f,1.09f,.22f),V(-.4f,0,1),Stop,EaseKind.Smooth),
                    H(.49f,.87f,V(-.36f,1.21f,.06f),V(-.63f,.05f,.78f),Stop),HGuard(m.Length)};
                m.Cues=new[]{C(.06f,Cue.Grunt),C(.34f,Cue.Whoosh)};
            }
            else if(kind==MoveKind.DashCut)
            {
                m.Length=1.43f;m.LiveFrom=.64f;m.LiveTo=.83f;m.LockAt=.40f;
                m.ArmorFrom=DashLaunch;m.ArmorTo=.83f;
                m.Sword=new[]{SStart(),
                    S(.34f,V(-.15f,1.45f,.19f),V(-.92f,.27f,-.3f),Stop,EaseKind.Smooth),
                    S(.46f,V(-.20f,1.30f,.20f),V(-.90f,0,-.40f),Stop,EaseKind.Smooth),
                    S(.60f,V(-.17f,1.32f,.20f),V(-.86f,0,.34f)),
                    S(.70f,V(.08f,1.38f,.42f),V(-.05f,.01f,1f)),
                    S(.79f,V(.42f,1.40f,.05f),V(.96f,.05f,-.27f)),
                    S(.89f,V(.40f,1.35f,-.20f),V(.60f,-.20f,-.77f),Stop,EaseKind.Out),
                    S(1.04f,V(.38f,1.33f,-.18f),V(.60f,-.20f,-.77f),Stop),SGuard(m.Length)};
                m.Body=new[]{BStart(),B(.33f,-43,4,-6,0,-.17f,0,3,Stop,EaseKind.Smooth),
                    B(.46f,-46,6,-4,8,-.14f,0,1,Stop),B(.70f,0,8,0,18,-.08f),
                    B(.89f,40,6,0,10,-.06f,0,0,Stop,EaseKind.Out),
                    B(1.04f,38,4,0,4,-.04f,0,0,Stop),BGuard(m.Length)};
                m.Shield=new[]{HStart(),H(.34f,1,V(-.38f,1.01f,.20f),V(-.45f,.1f,1),Stop,EaseKind.Smooth),
                    H(.46f,1,V(-.38f,1.02f,.21f),V(-.46f,.1f,1),Stop),
                    H(.89f,.80f,V(-.36f,1.1f,-.04f),V(-.8f,0,.4f),Stop),HGuard(m.Length)};
                m.Cues=new[]{C(.07f,Cue.Charge),C(.45f,Cue.Dematerialize),C(.64f,Cue.Whoosh)};
            }
            // Preserve the end of the visible follow-through before a branch.
            if(m.BranchAt>=0)m.BranchAt=Mathf.Max(m.BranchAt,m.LiveTo+.16f);
            return ringMoves[(int)kind]=m;
        }
    }
}