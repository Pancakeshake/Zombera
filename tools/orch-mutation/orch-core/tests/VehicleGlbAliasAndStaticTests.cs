using System.Reflection;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Web.Endpoints;

namespace OrchMutation.OrchCore.Tests;

[TestFixture]
public sealed class VehicleGlbAliasAndStaticTests
{
    [TestCase("svp_sedan.glb", "svp_sedan1.glb")]
    [TestCase("SVP_PICKUP.GLB", "svp_jeep4.glb")]
    [TestCase(" svp_van.glb ", "svp_microbus1.glb")]
    [TestCase("svp_car.glb", "svp_car1.glb")]
    [TestCase("svp_jeep.glb", "svp_jeep1.glb")]
    [TestCase("svp_suv.glb", "svp_jeep2.glb")]
    [TestCase("svp_sportcar.glb", "svp_sportcar1.glb")]
    [TestCase("svp_microbus.glb", "svp_microbus1.glb")]
    [TestCase("svp_truck.glb", "svp_truck1.glb")]
    [TestCase("svp_specialcar.glb", "svp_specialcar1.glb")]
    [TestCase("mil_car.glb", "mil_car1.glb")]
    [TestCase("mil_truck.glb", "mil_militarytruck1.glb")]
    [TestCase("mil_tank.glb", "mil_tank1.glb")]
    [TestCase("custom_car.glb", "custom_car.glb")]
    [TestCase("  ", "")]
    [TestCase(null, "")]
    public void ResolveVehicleGlbAlias_MapsAllKnownAliasesCaseInsensitively(string? input, string expected)
    {
        Assert.That(GameSimEndpoints.ResolveVehicleGlbAlias(input), Is.EqualTo(expected));
    }

    [Test]
    public void ServeStatic_HandlesError304AndHeaders()
    {
        var method = typeof(GameSimEndpoints).GetMethod("ServeStatic", BindingFlags.NonPublic | BindingFlags.Static)!;

        // 1. Error result -> Json statusCode
        var ctxErr = new DefaultHttpContext();
        var resErr = (IResult)method.Invoke(null, new object[] { ctxErr, new StaticFileResult(false, 403, "denied", null, null, null), 60 })!;
        Assert.That(resErr, Is.Not.Null);
        Assert.That(ctxErr.Response.Headers.ContainsKey("X-Content-Type-Options"), Is.False);

        // 2. ETag match -> 304 without setting cache headers
        var ctx304 = new DefaultHttpContext();
        ctx304.Request.Headers.IfNoneMatch = "\"abc123\"";
        var res304 = (IResult)method.Invoke(null, new object[] { ctx304, new StaticFileResult(true, 200, null, "model/gltf-binary", @"A:\fake.glb", "\"abc123\""), 3600 })!;
        Assert.That(res304, Is.Not.Null);
        Assert.That(ctx304.Response.Headers.ETag.ToString(), Is.Empty);

        // 3. Cache miss -> sets ETag, Cache-Control, and X-Content-Type-Options: nosniff
        var ctxOk = new DefaultHttpContext();
        var resOk = (IResult)method.Invoke(null, new object[] { ctxOk, new StaticFileResult(true, 200, null, "model/gltf-binary", @"A:\fake.glb", "\"xyz789\""), 3600 })!;
        Assert.That(resOk, Is.Not.Null);
        Assert.That(ctxOk.Response.Headers.ETag.ToString(), Is.EqualTo("\"xyz789\""));
        Assert.That(ctxOk.Response.Headers.CacheControl.ToString(), Is.EqualTo("private, max-age=3600"));
        Assert.That(ctxOk.Response.Headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
    }
}
