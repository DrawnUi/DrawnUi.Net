using System.Numerics;
using static System.MathF;
using M = System.Numerics.Matrix4x4;
using V = System.Numerics.Vector3;
namespace Isles;
public sealed partial class IslesPage
{
    int sky,water,boat,marker,foam,land;
    static M At(float x,float y,float z,float w=1,float h=1,float d=1)=>M.CreateScale(w,h,d)*M.CreateTranslation(x,y,z);
    readonly List<M> local=[];
    readonly List<int> group=[];
    readonly List<float> flex=[];
    static readonly V Cream=new(.95f,.88f,.7f), Orange=new(1,.08f,.012f), Dark=new(.013f,.036f,.055f);
    void Build(World3DGl w)
    {
        local.Clear();group.Clear();flex.Clear();
        w.SetLighting(new(-.45f,.82f,.37f),new(2.1f,1.94f,1.7f),new(.33f,.425f,.55f),new(.11f,.16f,.2f),new(.17f,.64f,.93f),1024,42,new(0,0,-10),.0028f,.104f);
        var sea=Mesh3D.FromIndexed([new(-200,0,-200),new(-200,0,200),new(200,0,200),new(200,0,-200)],
            [V.UnitY,V.UnitY,V.UnitY,V.UnitY],[0,1,2,0,2,3],[new(0,0),new(0,40),new(40,40),new(40,0)]);
        water=w.Add(sea,new(.002f,.147f,.177f),roughness:.24f,reflection:.89f);
        w.SetMap(water,World3DGl.Map.Normal,Ripples());
        w.SetSurface(water,.84f,.72f,castsShadow:false);
        local.Add(M.Identity);
        var panorama=w.SetEnvironmentHdr(Asset("sky.hdr"),.82f);
        sky=w.Add(Patch(90,40,(u,v)=>{
            float a=(u-.5f)*Tau,b=(.001f+v*.998f)*PI;
            return new V(Sin(b)*Cos(a),Cos(b),Sin(b)*Sin(a))*210;
        },true,p=>new(.5f+Atan2(p.Z,p.X)/Tau,Atan2(Sqrt(p.X*p.X+p.Z*p.Z),p.Y*1.76f)/PI)),new(.47f,.79f,1.2f));
        w.SetMap(sky,World3DGl.Map.Base,panorama,false);
        w.SetSurface(sky,exposure:1.24f,unlit:true,doubleSided:true,receivesShadow:false,castsShadow:false);
        local.Add(M.Identity);
        boat=w.Count;
        Runabout(w);
        marker=w.Count;
        // First hull panel carries boat pose. Other parts stay in hull-local space.
        for(int i=boat+1;i<marker;i++)w.SetParent(i,boat);
        w.Add(Mesh3D.LatheSmooth([(0f,-.78f),(.37f,-.78f),(.39f,-.5f),(.32f,-.33f),(.155f,.49f),(.15f,.69f),(.12f,.73f),(0f,.73f)],40),new(.82f,.047f,.006f),12,roughness:.37f,coat:.46f);
        w.Add(Mesh3D.LatheSmooth([(.262f,-.12f),(.209f,.12f)],40),Cream,12);
        w.Add(Mesh3D.LatheSmooth([(.31f,-.115f),(.424f,-.09f),(.434f,.08f),(.32f,.11f)],40),Dark,12);
        w.Add(Mesh3D.Torus(.094f,.019f),new(.29f,.33f,.32f),12);
        foam=w.Count;
        for(int i=marker;i<foam;i++)w.SetObjectMotion(i);
        resetMotion=true;
        InstallSpray(w);
        InstallRain(w);
        BuildWake(w);
        BuildBirds(w);
        land=w.Count;
        var rng=new Random(43);
        float Rand()=>rng.NextSingle();
        var batches=new Dictionary<(Mesh3D,V),List<(M,int)>>();
        void Place(Mesh3D mesh,V color,M mat,int id){
            if(!batches.TryGetValue((mesh,color),out var list))batches[(mesh,color)]=list=[];
            list.Add((mat,id));
        }
        var ridge=Ridge();var hill=Headland(12);var stone=Headland(4);var green=Bush();
        var fern=Scan("fern_02-2.mesh");
        shore.Clear();
        var samples=new V[3][];
        var rocks=new[]{Scan("rock_moss_set_01-0.mesh",out samples[0]),Scan("rock_moss_set_01-2.mesh",out samples[1]),Scan("rock_moss_set_01-3.mesh",out samples[2])};
        var rockMap=Texture3D.Decode(Asset("rock_moss_set_01_diff_1k.jpg"));
        var leafMap=Texture3D.DecodeWithAlpha(Asset("tree_small_02_leaves_diff_1k.jpg"),Asset("tree_small_02_leaves_alpha_1k.jpg"));
        var fernMap=Texture3D.DecodeWithAlpha(Asset("fern_02_diff_1k.jpg"),Asset("fern_02_alpha_1k.jpg"));
        var leaves=Palm(true);var fronds=Palm(false);var trunk=PalmTrunk();
        Place(ridge,new(.114f,.23f,.217f),M.Identity,-1);
        for(int i=0;i<10;i++){
            int sign=i%2==0?1:-1;
            float cx=sign*(22+Rand()*5);
            Place(hill,new(.95f,.87f,.7f),At(cx,-2,0,10,3.4f,13),i);
            Place(stone,new(.095f,.19f,.128f),M.CreateRotationY(i*2.4f)*At(cx+sign*(16+Rand()*9),-4,-3,15,10+Rand()*14,19),i);
            for(int j=0;j<17;j++){
                float offset=Rand()*16-8;
                Place(green,new(.31f,.39f,.16f),M.CreateRotationY(j)*At(cx+sign*(Rand()*9-4),.44f,offset,2.7f,1.2f+Rand()*2.75f,2.7f),i);
                var rock=M.CreateRotationY(j)*At(cx+sign*(Rand()*6-10),.09f,offset*1.4f,1.25f,.75f+Rand()*1.4f,1.34f);
                Place(rocks[j%3],new(.53f,.56f,.53f),rock,i);
                foreach(var vertex in samples[j%3]){
                    var v=V.Transform(vertex,rock);
                    if(Abs(v.X)<Limit+2.2f && v.Y>=-.18f && v.Y<=.97f)shore.Add((i,v.X,v.Z));
                }
                Place(fern,new(.36f,.48f,.17f),M.CreateRotationY(j)*At(cx-sign*(3+j%5),1,offset,5,4.5f,5),i);
            }
            for(int j=0;j<7;j++){
                float h=4.2f+Rand()*4,lean=sign*(Rand()*.45f-.04f),size=1.05f+Rand()*.65f;
                var origin=new V(cx-sign*(3+Rand()*3),.48f,j*2.4f-7);
                var tip=origin+new V(-Sin(lean)*h,Cos(lean)*h,0);
                Place(trunk,new(.32f,.23f,.15f),M.CreateScale(1,h,1)*M.CreateRotationZ(lean)*M.CreateTranslation((tip+origin)*.5f),i);
                var crown=M.CreateScale(size)*M.CreateRotationY(Rand()*Tau)*M.CreateTranslation(tip);
                Place(leaves,new(.122f,.215f,.038f),crown,i);
                Place(fronds,new(.049f,.119f,.028f),crown,i);
            }
        }
        var undergrowth=new HashSet<int>();
        var pictures=new Dictionary<string,Texture3D>();
        Texture3D Picture(string name)=>pictures.TryGetValue(name,out var p)?p:pictures[name]=Texture3D.Decode(Asset(name));
        // Same look for an island model and for its lighter twin.
        int Model(Mesh3D shape,Mesh3D mesh,V color,int copies){
            bool foliage=mesh==green||mesh==fern||mesh==leaves||mesh==fronds;
            int id=w.Add(shape,color,copies,roughness:foliage||mesh==trunk?.93f:.57f);
            if(mesh==leaves||mesh==fronds)w.SetSurface(id,doubleSided:true);
            if(mesh==trunk)w.SetMap(id,World3DGl.Map.Base,Bark());
            if(mesh==hill||mesh==stone||mesh==ridge){
                string prefix=mesh==hill?"cliff_side":"aerial_grass_rock";
                w.SetMap(id,World3DGl.Map.Base,Picture(prefix+"_diff.jpg"));
                w.SetMap(id,World3DGl.Map.Normal,Picture(prefix+"_nor_gl.jpg"));
            }
            if(rocks.Contains(mesh))w.SetMap(id,World3DGl.Map.Base,rockMap);
            if(mesh==green||mesh==fern){
                w.SetMap(id,World3DGl.Map.Base,mesh==green?leafMap:fernMap,false);
                w.SetSurface(id,alphaCutoff:.37f,doubleSided:true,castsShadow:false);
            }
            return id;
        }
        var first=new Dictionary<Mesh3D,int>();
        foreach(var (key,batch) in batches){
            var mesh=key.Item1;
            int id=first[mesh]=Model(mesh,mesh,key.Item2,batch.Count);
            // Phones leave bushes and ferns out of the water mirror: palms, rocks and hills cover them there.
            if(Phone&&(mesh==green||mesh==fern))undergrowth.UnionWith(Enumerable.Range(id,batch.Count));
            foreach(var (mat,island) in batch){group.Add(island);local.Add(mat);
                flex.Add(mesh==leaves?.106f:mesh==fronds?.074f:mesh==fern?.039f:mesh==green?.02f:0);}
        }
        w.SetPlane(Enumerable.Range(boat,foam-boat).Concat(Enumerable.Range(land,w.Count-land)).Where(i=>!undergrowth.Contains(i)).ToArray());
        w.SetReceiver(water,true);
        if(Phone){
            // A far or mirrored model is a few pixels per detail: phones draw a lighter twin there.
            foreach(var (mesh,light,distance) in new[]{
                (leaves,Palm(true,3),52f),(fronds,Palm(false,3),52f),
                (rocks[0],Scan("rock_moss_set_01-0-far.mesh"),28f),(rocks[1],Scan("rock_moss_set_01-2-far.mesh"),28f),(rocks[2],Scan("rock_moss_set_01-3-far.mesh"),28f),
                (hill,Headland(12,48,20),48f),(stone,Headland(4,48,20),48f)}){
                var (key,copies)=batches.First(b=>b.Key.Item1==mesh);
                int twin=Model(light,mesh,key.Item2,1);
                w.SetVisible(twin,false);
                for(int i=first[mesh];i<first[mesh]+copies.Count;i++){
                    w.SetPlanarMesh(i,twin);
                    w.SetDistantLod(i,twin,distance,distance*1.15f);
                }
            }
        }
        InstallLights(w);
    }
    void Pose(M[] m){
        m[sky]=At(x,3,9);
        m[water]=At(0,0,(distance+time*.42f)%10);
        var hull=M.CreateRotationZ(-steer*.16f+bank)*M.CreateRotationX(.022f+.014f*Sin(3*time))*
            M.CreateRotationY(HullYaw)*M.CreateTranslation(x,.035f*Sin(4*time),0);
        m[boat]=hull;
        for(int i=boat+1;i<marker;i++)m[i]=local[i];
        for(int i=0;i<6;i++){
            int g=Math.Max(0,gate-1)+i;
            for(int j=0;j<2;j++){
                int idx=marker+2*i+j;
                var b=moorings[Slot(g,j)];
                if(b.GateId!=g)b=default;
                var p=At(0,.59f,0)*M.CreateRotationZ(-b.Lean-.13f*b.Offset)*
                    At(MarkerX(g,j)+b.Offset,.09f+.07f*Sin(2*time+j),GateZ(g,distance));
                m[idx]=p;m[idx+12]=At(0,.1f,0)*p;m[idx+24]=At(0,-.59f,0)*p;m[idx+36]=M.CreateRotationX(PI/2)*At(0,.79f,0)*p;
            }
        }
        Fly(m);
        WakePose(m);
        for(int i=land;i<land+group.Count;i++){
            var p=local[marker+i-land];
            float sway=flex[i-land];
            if(sway>0){
                var anchor=p.Translation;
                float phase=.23f*anchor.X+.18f*anchor.Z+group[i-land]*.7f;
                float gust=.34f+.51f*Sin(time*1.86f-phase)+.24f*Sin(time*3.47f-phase*.68f+14*sway);
                p.Translation=V.Zero;
                p*=M.CreateRotationZ(-sway*gust)*M.CreateRotationX(.4f*sway*gust);
                p.Translation=anchor;
            }
            if(group[i-land]>=0)p.M43+=IslandZ(group[i-land],distance);
            m[i]=p;
        }
    }
}
