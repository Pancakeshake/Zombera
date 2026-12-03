// Time the live renderer and simulation at the house reached by the walking regression.
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class BuildingStairCityReview
    {
        private async Task SampleOccupiedCity(ZomberaMain main,int building,string output)
        {
            var lot=main.WorldScene.Buildings[building];
            main.SetCameraControl(lot.X,lot.Z,45f,62f,25f);
            main.Subsystems.WorldBuilder.SetBuildingRoofCutaway(building,0);
            int settle=0;
            do { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); settle++; }
            while (settle<90 || (settle<600 && main.Subsystems.WorldBuilder is ZomberaSceneBuilder {StreamingBusy:true}));
            double[] timings=new double[120];
            var clock=Stopwatch.StartNew();
            for (int i=0;i<timings.Length;i++)
            {
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                timings[i]=clock.Elapsed.TotalMilliseconds; clock.Restart();
            }
            Array.Sort(timings);
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using var image=GetViewport().GetTexture().GetImage();
            if (image.SavePng(output+".png")!=Error.Ok) throw new IOException("Live city capture failed.");
            var data=new {building,lot.X,lot.Z,frames=timings.Length,settle,medianMs=timings[59],p95Ms=timings[113],
                p99Ms=timings[118],size=new[]{image.GetWidth(),image.GetHeight()},renderer=RenderingServer.GetCurrentRenderingDriverName(),
                drawCalls=Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)};
            File.WriteAllText(output+".frames.json",JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}
