using UnityEngine;

namespace CedarRally
{
    public sealed partial class Bulldozer
    {
        // Raised enamel plates. The strokes are welded with the tractor paint batches.
        void Markings()
        {
            Color enamel = new(.94f,.89f,.75f);
            Color black = new(.045f,.036f,.026f);
            void PlateAt(Vector3 p, float yaw, string label, float width, float height)
            {
                var rotation = Quaternion.Euler(0,yaw,0);
                void Bar(float x,float y,float z,float w,float h,Color color) =>
                    Part("Enamel",transform,p+rotation*new Vector3(-x,y,z),new(w,h,.004f),color,rotation);
                Bar(0,0,.005f,width,height,black);
                float dx=width/(label.Length*6+1), dy=height/9;
                for(int i=0;i<label.Length;i++)
                {
                    // Five columns, seven bits per column from top down.
                    string glyph=label[i] switch {
                        'C'=>"3E41414122", 'A'=>"7E0909097E", 'T'=>"01017F0101",
                        'E'=>"7F49494941", 'R'=>"7F09192946", 'P'=>"7F09090906",
                        'I'=>"41417F4141", 'L'=>"7F40404040", 'D'=>"7F4141413E",
                        '8'=>"3649494936", 'H'=>"7F0808087F", _=>"0000000000"
                    };
                    for(int j=0;j<5;j++)
                    {
                        int bits=System.Convert.ToInt32(glyph.Substring(j*2,2),16);
                        for(int k=0;k<7;k++)
                        {
                            if((bits & (1<<k))==0) continue;
                            int top=k;
                            while(k<6 && (bits & (2<<k))!=0) k++;
                            Bar((i*6+j+1.5f)*dx-width/2,(3-(top+k)*.5f)*dy,.009f,dx,(k-top+1)*dy,enamel);
                        }
                    }
                }
            }
            PlateAt(new(0,2.26f,2.5f),0,"CATERPILLAR",1.19f,.16f);
            foreach(int side in new[]{-1,1})
            {
                PlateAt(new(side*.975f,1.83f,-1.32f),side*90,"D8H",.28f,.135f);
                PlateAt(new(side*.645f,2.29f,.93f),side*90,"CATERPILLAR",.94f,.115f);
            }
        }
    }
}
