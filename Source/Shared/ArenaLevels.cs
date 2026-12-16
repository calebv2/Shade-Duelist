using UnityEngine;

namespace ShadeDuelistMod
{
    // Difficulty levels (0.4.9) and where the difficulty board sits. The board is the rules sign mirrored to the
    // right-hand corner of the start room (HallGates.TrialSign: room origin (-2.055, 0, 1.62), yaw -40, room
    // centre z -13.5, face 1.45 m square at board z -0.063). The server checks hands against these rows; the
    // client draws the board and the row frames from the same numbers.
    internal static class ArenaLevels
    {
        internal const int Count=5,Default=3;
        internal static readonly string[] Names={"Novice","Apprentice","Standard","Veteran","Master"};
        internal static readonly string[] Roman={"I","II","III","IV","V"};
        internal static readonly string[] Pays={"a quarter of the full loot","half the full loot","the full loot","one and a half times the full loot","double the full loot"};
        internal static bool Valid(int level)=>level>=1&&level<=Count;
        internal static string Label(int level)=>Valid(level)?Roman[level-1]+", "+Names[level-1]:level.ToString();

        internal const float RoomZ=-13.5f;
        internal static readonly Vector3 Origin=new Vector3(-2.055f,0,1.62f);
        internal static readonly Quaternion Turn=Quaternion.Euler(0,-40,0);
        // Hall-local point -> the unmirrored rules-sign frame (x across the face, y up, z out of the face's back).
        internal static Vector3 BoardLocal(Vector3 hall)=>Quaternion.Inverse(Turn)*(new Vector3(-hall.x,hall.y,hall.z-RoomZ)-Origin);
        // Row bands of the painted face (Arena\DifficultyBoard.ps1, 512-pixel layout).
        internal static float RowTopPx(int i)=>182f+62f*i;
        internal static float RowBottomPx(int i)=>i==Count-1?494f:182f+62f*(i+1);
        internal static float FaceY(float px)=>2.175f-px/512f*1.45f;
        internal const float FaceHalfWidth=.70f;
        // A hand on a row: within 17 cm in front of the face, up to 6 cm into the board (it has no collider).
        internal static int RowAt(Vector3 hallLocal)
        {
            var b=BoardLocal(hallLocal);
            if(b.x<-FaceHalfWidth||b.x>FaceHalfWidth||b.z<-.23f||b.z>.06f)return 0;
            for(int i=0;i<Count;i++)if(b.y<=FaceY(RowTopPx(i))&&b.y>FaceY(RowBottomPx(i)))return i+1;
            return 0;
        }
    }
}
