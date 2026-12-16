using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace ShadeDuelistMod
{
    // Difficulty board (0.4.9 draft): the rules sign's exact twin on the right-hand corner of the start room,
    // mirrored across the hall's centre line, with its own painted face (Bundle\difficulty-board.png, made by
    // Arena\DifficultyBoard.ps1 in the rules sign's style). Built at run time in the hall's painted format
    // (texture layer in uv0.z, tone in the vertex colour, hall-local position and normal in uv1/uv2), drawn
    // with the hall's own material; the face uses a copy of the hall's texture array whose rules-sign layer
    // holds the difficulty art, so both boards take the same lamp light. The row this player picked gets an
    // ember frame (LevelRows, set by ArenaClient from the server's pick message). No colliders: the server
    // reads hands against ArenaLevels.RowAt.
    internal static class ArenaBoard
    {
        internal const int Count=5;
        const float Stone=0,Iron=6,Timber=2,Rules=8,Enamel=9;
        const float RoomZ=ArenaLevels.RoomZ;
        static readonly Color iron=T(.79f,.94f,1.16f),charred=T(.58f,.65f,.83f),dark=T(.41f,.48f,.62f),
            notice=T(.97f,1f,1f,.795f),ember=T(.98f,.54f,.194f,1.06f);
        static Color T(float r,float g,float b,float lit=0f)=>new Color(r,g,b,lit);

        sealed class Geo
        {
            readonly List<Vector3> pos=new List<Vector3>(),nrm=new List<Vector3>(),uv=new List<Vector3>();
            readonly List<Color> tone=new List<Color>();readonly List<int> tris=new List<int>();
            // The rules sign's room coordinates, moved to the hall and mirrored to the right-hand side.
            static Vector3 M(Vector3 p)=>new Vector3(-p.x,p.y,p.z+RoomZ);
            static Vector3 D(Vector3 d)=>new Vector3(-d.x,d.y,d.z);
            void V(Vector3 p,Vector3 n,Color c,float layer,float u,float v){pos.Add(p);nrm.Add(n);tone.Add(c);uv.Add(new Vector3(u,v,layer));}
            internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color t,float layer,Vector3 facing,float u0=0,float v0=0,float u1=1,float v1=1)
            {
                a=M(a);b=M(b);c=M(c);d=M(d);facing=D(facing);
                var n=Vector3.Cross(b-a,d-a).normalized;bool flip=Vector3.Dot(n,facing)<0;if(flip)n=-n;int j=pos.Count;
                V(a,n,t,layer,u0,v0);V(b,n,t,layer,u1,v0);V(c,n,t,layer,u1,v1);V(d,n,t,layer,u0,v1);
                if(flip)tris.AddRange(new[]{j,j+2,j+1,j,j+3,j+2});else tris.AddRange(new[]{j,j+1,j+2,j,j+2,j+3});
            }
            // HallGeometry.Block with no chamfer (every rules-sign part uses none).
            internal void Box(Vector3 mid,Vector3 size,Color f,float layer,Quaternion rot)
            {
                var h=size*.5f;Vector3 x=rot*Vector3.right*h.x,y=rot*Vector3.up*h.y,z=rot*Vector3.forward*h.z;
                Quad(mid-x-y-z,mid+x-y-z,mid+x+y-z,mid-x+y-z,f,layer,-z);
                Quad(mid+x-y+z,mid-x-y+z,mid-x+y+z,mid+x+y+z,f,layer,z);
                Quad(mid-x-y+z,mid-x-y-z,mid-x+y-z,mid-x+y+z,f,layer,-x);
                Quad(mid+x-y-z,mid+x-y+z,mid+x+y+z,mid+x+y-z,f,layer,x);
                Quad(mid-x+y-z,mid+x+y-z,mid+x+y+z,mid-x+y+z,f,layer,y);
                Quad(mid-x-y-z,mid+x-y-z,mid+x-y+z,mid-x-y+z,f,layer,-y);
            }
            internal void Bar(Vector3 a,Vector3 b,float width,float depth,Color f,float layer,Vector3 face)
            {
                var axis=(b-a).normalized;
                Box((a+b)*.5f,new Vector3(width,(b-a).magnitude,depth),f,layer,Quaternion.LookRotation(face,axis));
            }
            internal GameObject Build(Transform hall,string name,Material material)
            {
                var m=new Mesh{name=name};
                m.SetVertices(pos);m.SetNormals(nrm);m.SetColors(tone);m.SetUVs(0,uv);m.SetUVs(1,pos);m.SetUVs(2,nrm);
                m.SetTriangles(tris,0);m.RecalculateBounds();
                var go=new GameObject(name);go.transform.SetParent(hall,false);
                go.AddComponent<MeshFilter>().sharedMesh=m;go.AddComponent<MeshRenderer>().sharedMaterial=material;
                return go;
            }
        }


        // Returns the five row highlights (index 0 = level 1), all hidden; null if the hall art is missing.
        internal static GameObject[] Add(Transform hall)
        {
            Material paint=null;
            foreach(var r in hall.GetComponentsInChildren<MeshRenderer>(true))
                if(r.sharedMaterial!=null&&r.sharedMaterial.HasProperty("_Surfaces")){paint=r.sharedMaterial;break;}
            if(paint==null){Core.Warn("ARENA_BOARD no hall material");return null;}
            var origin=ArenaLevels.Origin;var rot=ArenaLevels.Turn;
            Vector3 F(float x,float y,float z=0)=>origin+rot*new Vector3(x,y,z);
            var frame=new Geo();
            void Shape(float x,float y,float z,Vector3 size,Color c,float layer)=>frame.Box(F(x,y,z),size,c,layer,rot);
            foreach(int s in new[]{-1,1})
            {
                foreach(int r in new[]{-1,1})
                {
                    float y=1.45f+r*.46f;
                    var start=F(s*.54f,y,.041f);
                    var end=s<0?new Vector3(-2.96f,y,1.49f):new Vector3(-1.88f,y,2.51f);
                    frame.Bar(start,end,.083f,.106f,iron,Iron,Vector3.up);
                    Shape(s*.54f,y,.088f,new Vector3(.18f,.164f,.085f),iron,Iron);
                }
                Shape(s*.755f,1.45f,0,new Vector3(.076f,1.54f,.168f),charred,Timber);
                Shape(0,1.45f+s*.755f,0,new Vector3(1.60f,.078f,.17f),charred,Timber);
                foreach(int r in new[]{-1,1})Shape(s*.754f,1.45f+r*.755f,-.016f,new Vector3(.106f,.106f,.168f),iron,Iron);
            }
            Shape(0,1.45f,0,new Vector3(1.47f,1.47f,.12f),dark,Iron);
            frame.Build(hall,"Difficulty board",paint);

            var art=FaceMaterial(paint);
            if(art!=null)
            {
                // u runs right to left before the mirror, so the text reads correctly after it.
                var face=new Geo();
                face.Quad(F(-.725f,.725f,-.063f),F(.725f,.725f,-.063f),F(.725f,2.175f,-.063f),F(-.725f,2.175f,-.063f),notice,Rules,rot*Vector3.back,1,0,0,1);
                face.Build(hall,"Difficulty board face",art);
            }

            var rows=new GameObject[Count];
            for(int i=0;i<Count;i++)
            {
                var g=new Geo();float top=ArenaLevels.FaceY(ArenaLevels.RowTopPx(i)+3),bottom=ArenaLevels.FaceY(ArenaLevels.RowBottomPx(i)-3);
                const float x0=-ArenaLevels.FaceHalfWidth,x1=ArenaLevels.FaceHalfWidth,w=.014f,z=-.068f;
                void Strip(float ax,float ay,float bx,float by)=>g.Quad(F(ax,ay,z),F(bx,ay,z),F(bx,by,z),F(ax,by,z),ember,Enamel,rot*Vector3.back);
                Strip(x0,top-w,x1,top);Strip(x0,bottom,x1,bottom+w);Strip(x0,bottom,x0+w,top);Strip(x1-w,bottom,x1,top);
                rows[i]=g.Build(hall,"Difficulty row "+(i+1),paint);rows[i].SetActive(false);
            }
            return rows;
        }

        static Material faceMaterial;
        // A copy of the hall material whose rules layer holds the difficulty art. Every other layer is a
        // straight GPU copy of the hall's own array.
        static Material FaceMaterial(Material paint)
        {
            if(faceMaterial!=null)return faceMaterial;
            try
            {
                var src=paint.GetTexture("_Surfaces") as Texture2DArray;
                if(src==null||src.depth<=(int)Rules)throw new InvalidDataException("hall texture array missing");
                byte[] png;
                using(var stream=typeof(ArenaBoard).Assembly.GetManifestResourceStream("Hearthring.DifficultyBoard"))
                {
                    if(stream==null)throw new InvalidDataException("board art missing");
                    png=new byte[stream.Length];stream.Read(png,0,png.Length);
                }
                var image=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
                if(!ImageConversion.LoadImage(image,png))throw new InvalidDataException("board art unreadable");
                // Same path as the editor build (HallGeometry.ResetMaterials): stored bytes unconverted, DXT1, mips.
                var rt=RenderTexture.GetTemporary(src.width,src.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
                var prev=RenderTexture.active;
                var layer=new Texture2D(src.width,src.height,TextureFormat.RGB24,true,true);
                try{Graphics.Blit(image,rt);RenderTexture.active=rt;layer.ReadPixels(new Rect(0,0,src.width,src.height),0,0);layer.Apply(true);}
                finally{RenderTexture.active=prev;RenderTexture.ReleaseTemporary(rt);UnityEngine.Object.Destroy(image);}
                layer.Compress(true);
                var dst=new Texture2DArray(src.width,src.height,src.depth,src.graphicsFormat,src.mipmapCount>1?TextureCreationFlags.MipChain:TextureCreationFlags.None)
                    {name="Hall surfaces (difficulty board)",wrapMode=src.wrapMode,filterMode=src.filterMode,anisoLevel=src.anisoLevel};
                for(int i=0;i<src.depth;i++)if(i!=(int)Rules)Graphics.CopyTexture(src,i,dst,i);
                Graphics.CopyTexture(layer,0,dst,(int)Rules);
                var made=layer.graphicsFormat;UnityEngine.Object.Destroy(layer);
                faceMaterial=new Material(paint){name="Hearthring (difficulty board)"};
                faceMaterial.SetTexture("_Surfaces",dst);
                Core.Log("ARENA_BOARD art ready format="+src.graphicsFormat+" layer="+made+" size="+src.width+" depth="+src.depth);
                return faceMaterial;
            }
            catch(Exception e){Core.Warn("ARENA_BOARD art unavailable: "+e.Message);return null;}
        }
    }
}
