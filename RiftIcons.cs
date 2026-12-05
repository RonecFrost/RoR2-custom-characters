using UnityEngine;
namespace RiftwalkerMod
{
    internal static class RiftIcons
    {
        private static float Segment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 d=b-a; return (p-a-d*Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude)).magnitude;
        }
        private static float Ring(Vector2 p, Vector2 center, float radius) => Mathf.Abs((p-center).magnitude-radius);
        private static float Shape(string key, Vector2 p)
        {
            float x=p.x,y=p.y,r=p.magnitude;
            switch(key)
            {
                case "PRIMARY":
                    return Mathf.Min(Segment(p,new Vector2(-.64f,-.55f),new Vector2(.58f,.67f)), 
                        Mathf.Min(Segment(p,new Vector2(-.72f,.27f),new Vector2(.25f,.73f)),Segment(p,new Vector2(-.27f,-.73f),new Vector2(.72f,-.27f))));
                case "SECONDARY":
                    return Mathf.Min(Mathf.Min(Mathf.Abs(x),Mathf.Abs(y)) + Mathf.Max(0,r-.77f)*3f, Ring(p,Vector2.zero,.20f));
                case "UTILITY":
                    float a=Ring(new Vector2(x*1.45f,y),new Vector2(-.58f,0),.55f);
                    float b=Ring(new Vector2(x*1.45f,y),new Vector2(.58f,0),.55f);
                    float arrow=Mathf.Min(Segment(p,new Vector2(-.42f,0),new Vector2(.42f,0)),Mathf.Min(Segment(p,new Vector2(.42f,0),new Vector2(.17f,.22f)),Segment(p,new Vector2(.42f,0),new Vector2(.17f,-.22f))));
                    return Mathf.Min(Mathf.Min(a,b),arrow);
                case "SPECIAL":
                    float dist=Ring(p,Vector2.zero,.36f);
                    for(int i=0;i<8;i++) {float theta=i*Mathf.PI/4;var d=new Vector2(Mathf.Cos(theta),Mathf.Sin(theta));dist=Mathf.Min(dist,Segment(p,d*.43f,d*.80f));}
                    return Mathf.Min(dist,Mathf.Min(Segment(p,new Vector2(-.19f,-.27f),new Vector2(.13f,.27f)),Segment(p,new Vector2(.13f,.27f),new Vector2(-.10f,.42f))));
                default:
                    float eye=Mathf.Abs(Mathf.Abs(y)-.40f*Mathf.Sqrt(Mathf.Max(0,1f-x*x/.64f)))+Mathf.Max(0,Mathf.Abs(x)-.8f);
                    return Mathf.Min(eye,Ring(p,Vector2.zero,.19f));
            }
        }
        public static Sprite Make(string key)
        {
            const int n=128;
            var t=new Texture2D(n,n,TextureFormat.RGBA32,false) {name="Riftwalker_"+key, filterMode=FilterMode.Bilinear, wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color[n*n];
            for(int y=0;y<n;y++) for(int x=0;x<n;x++)
            {
                var p=new Vector2((x+.5f)/n*2-1,(y+.5f)/n*2-1);
                float d=Shape(key,p);
                float glow=Mathf.Exp(-d*12);
                float stroke=1-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.026f,.067f,d));
                float edge=Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.y));
                Color bg=Color.Lerp(new Color(.055f,.025f,.12f),new Color(.20f,.075f,.34f),Mathf.Clamp01(1-p.magnitude));
                Color col=Color.Lerp(bg,new Color(.54f,.21f,.91f),glow*.8f);
                col=Color.Lerp(col,new Color(.94f,.82f,1),stroke);
                float border=1-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.014f,.032f,Mathf.Abs(edge-.91f)));
                pixels[y*n+x]=Color.Lerp(col,new Color(.50f,.31f,.76f),border*.8f);
            }
            t.SetPixels(pixels);t.Apply(false,false);
            return Sprite.Create(t,new Rect(0,0,n,n),new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect);
        }
    }
}
