using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PsychologyVR
{
    // Small builder for soft-edged furniture and props. Units are metres.
    public sealed class MeshSketch
    {
        readonly List<Vector3> points=new List<Vector3>(),normals=new List<Vector3>();
        readonly List<Vector2> uvs=new List<Vector2>();
        readonly List<int> triangles=new List<int>();
        public Matrix4x4 At=Matrix4x4.identity;
        public float UvPerMetre=.5f;
        public Rect? Cell;                 // Use one cell of a picture atlas instead of metre mapping.
        int Add(Vector3 p,Vector3 n,Vector2 uv){points.Add(At.MultiplyPoint3x4(p));normals.Add(At.MultiplyVector(n).normalized);uvs.Add(uv);return points.Count-1;}
        void Tri(int a,int b,int c)
        {
            var outward=normals[a]+normals[b]+normals[c];
            bool front=Vector3.Dot(Vector3.Cross(points[b]-points[a],points[c]-points[a]),outward)>=0;
            triangles.Add(a);triangles.Add(front?b:c);triangles.Add(front?c:b);
        }
        void Quad(int a,int b,int c,int d){Tri(a,b,c);Tri(a,c,d);}
        Vector2 Map(Vector3 p,int axis,Vector3 half)
        {
            float u=axis==0?p.z:p.x,v=axis==1?p.z:p.y;
            if(!Cell.HasValue)return new Vector2(u,v)*UvPerMetre;
            var h=new Vector2(axis==0?half.z:half.x,axis==1?half.z:half.y);var r=Cell.Value;
            return new Vector2(Mathf.Lerp(r.xMin,r.xMax,u/(2*h.x)+.5f),Mathf.Lerp(r.yMin,r.yMax,v/(2*h.y)+.5f));
        }
        // A box with softened edges; the light catches the edge as it does on real furniture.
        public MeshSketch Box(Vector3 centre,Vector3 size,float bevel=.004f)
        {
            var h=size*.5f;bevel=Mathf.Min(bevel,Mathf.Min(h.x,Mathf.Min(h.y,h.z))*.9f);
            var keep=At;At=At*Matrix4x4.Translate(centre);int first=points.Count;
            for(int c=0;c<8;c++)
            {
                var s=new Vector3((c&1)==0?-1:1,(c&2)==0?-1:1,(c&4)==0?-1:1);
                for(int axis=0;axis<3;axis++)
                {
                    var p=new Vector3(s.x*(h.x-bevel),s.y*(h.y-bevel),s.z*(h.z-bevel));p[axis]=s[axis]*h[axis];
                    var n=Vector3.zero;n[axis]=s[axis];Add(p,n,Map(Cell.HasValue?p:p+centre,axis,h));
                }
            }
            int V(int c,int axis)=>first+c*3+axis;
            for(int axis=0;axis<3;axis++)
            {
                int a=1<<axis,b=1<<((axis+1)%3),d=1<<((axis+2)%3);
                for(int side=0;side<2;side++){int o=side*a;Quad(V(o,axis),V(o|b,axis),V(o|b|d,axis),V(o|d,axis));}
                // Edges running along this axis.
                int m=(axis+1)%3,k=(axis+2)%3;
                foreach(int o in new[]{0,b,d,b|d})Quad(V(o,m),V(o|a,m),V(o|a,k),V(o,k));
            }
            for(int c=0;c<8;c++)Tri(V(c,0),V(c,1),V(c,2));
            At=keep;return this;
        }
        // Turned shapes: lamps, vases, cups. Profile points are (radius, height), bottom to top.
        public MeshSketch Lathe(Vector3 centre,Vector2[] profile,int sides=28)
        {
            var keep=At;At=At*Matrix4x4.Translate(centre);float length=0;
            Vector2 Normal(int i){var d=(profile[i+1]-profile[i]).normalized;return new Vector2(d.y,-d.x);}
            for(int i=0;i<profile.Length-1;i++)
            {
                float next=length+(profile[i+1]-profile[i]).magnitude;var n=Normal(i);var low=n;var high=n;
                if(i>0&&Vector2.Dot(n,Normal(i-1))>.75f)low=(n+Normal(i-1)).normalized;
                if(i<profile.Length-2&&Vector2.Dot(n,Normal(i+1))>.75f)high=(n+Normal(i+1)).normalized;
                int row=points.Count;
                for(int s=0;s<=sides;s++)
                {
                    float angle=s*Mathf.PI*2/sides;var d=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));float u=(float)s/sides;
                    Add(d*profile[i].x+Vector3.up*profile[i].y,d*low.x+Vector3.up*low.y,new Vector2(u,length));
                    Add(d*profile[i+1].x+Vector3.up*profile[i+1].y,d*high.x+Vector3.up*high.y,new Vector2(u,next));
                }
                for(int s=0;s<sides;s++){int a=row+s*2;Quad(a,a+1,a+3,a+2);}
                length=next;
            }
            At=keep;return this;
        }
        public MeshSketch Rod(Vector3 a,Vector3 b,float radius,int sides=14)
        {
            var keep=At;At=At*Matrix4x4.TRS(a,Quaternion.FromToRotation(Vector3.up,b-a),Vector3.one);float l=(b-a).magnitude;
            Lathe(Vector3.zero,new[]{new Vector2(0,0),new Vector2(radius,0),new Vector2(radius,l),new Vector2(0,l)},sides);At=keep;return this;
        }
        // A flat picture facing "normal", with "up" at the top of the image.
        public MeshSketch Picture(Vector3 centre,Vector3 normal,Vector3 up,float width,float height)
        {
            var right=Vector3.Cross(up,-normal).normalized*width*.5f;var top=up.normalized*height*.5f;
            int a=Add(centre-right-top,normal,new Vector2(0,0)),b=Add(centre-right+top,normal,new Vector2(0,1)),c=Add(centre+right+top,normal,new Vector2(1,1)),d=Add(centre+right-top,normal,new Vector2(1,0));
            Quad(a,b,c,d);return this;
        }
        // A round picture, for clock faces and drinks.
        public MeshSketch Disc(Vector3 centre,Vector3 normal,Vector3 up,float radius,int sides=48)
        {
            var right=Vector3.Cross(up,-normal).normalized;up=up.normalized;int middle=Add(centre,normal,new Vector2(.5f,.5f));
            for(int i=0;i<=sides;i++){float a=i*Mathf.PI*2/sides,x=Mathf.Cos(a),y=Mathf.Sin(a);Add(centre+(right*x+up*y)*radius,normal,new Vector2(x,y)*.5f+Vector2.one*.5f);}
            for(int i=1;i<=sides;i++)Tri(middle,middle+i,middle+i+1);return this;
        }
        public Mesh ToMesh(string name)
        {
            var mesh=new Mesh{name=name,indexFormat=points.Count>65000?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(points);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);mesh.RecalculateTangents();mesh.RecalculateBounds();return mesh;
        }
        public GameObject Build(string name,Transform parent,Material material,bool shadows=true)
        {
            var o=new GameObject(name);o.transform.SetParent(parent,false);o.AddComponent<MeshFilter>().sharedMesh=ToMesh(name);
            var r=o.AddComponent<MeshRenderer>();r.sharedMaterial=material;r.shadowCastingMode=shadows?ShadowCastingMode.On:ShadowCastingMode.Off;return o;
        }
    }
}
