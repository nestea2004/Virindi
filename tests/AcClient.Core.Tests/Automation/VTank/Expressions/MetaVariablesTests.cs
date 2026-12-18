using AcClient.Core.Automation.VTank.Expressions;

namespace AcClient.Core.Tests.Automation.VTank.Expressions;

/// <summary>Kept variables: per character and per server, saved to files and read back.</summary>
public class MetaVariablesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "virindi-metavars-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private MetaVariables Open() => new(
        JsonFileMetaVariableStore.ForCharacter(_folder, "My Server", "Aerin"),
        JsonFileMetaVariableStore.ForServer(_folder, "My Server"));

    [Fact]
    public void Persistent_and_global_variables_survive_a_restart_and_memory_does_not()
    {
        var engine = new MetaExpressionEngine(variables: Open());
        engine.Evaluate("$mem=1;@HKCow=1;@route=`Hunt Route`;&RBMaster=1;@list=listcreate[1,a];@dict=dictcreate[k,2];@where=coordinateparse[`1.5N, 2.5W`]");
        Assert.True(File.Exists(Path.Combine(_folder, "metavars", "My Server", "Aerin.json")));
        Assert.True(File.Exists(Path.Combine(_folder, "metavars", "My Server", "_global.json")));

        var again = new MetaExpressionEngine(variables: Open());
        Assert.Equal(0.0, again.Evaluate("$mem"));
        Assert.Equal(1.0, again.Evaluate("@HKCow==1&&&RBMaster==1"));
        Assert.Equal("Hunt Route", again.Evaluate("@route"));
        Assert.Equal("[1,a]", again.Evaluate("cstr[@list]"));
        Assert.Equal(2.0, again.Evaluate("@dict{k}"));
        Assert.Equal("1.5N, 2.5W", again.Evaluate("coordinatetostring[@where]"));

        again.Evaluate("clearpvar[HKCow];clearallgvars[]");
        var third = new MetaExpressionEngine(variables: Open());
        Assert.Equal(0.0, third.Evaluate("testpvar[HKCow]"));
        Assert.Equal(0.0, third.Evaluate("testgvar[RBMaster]"));
        Assert.Equal(1.0, third.Evaluate("testpvar[route]"));
    }

    [Fact]
    public void Values_encode_and_decode()
    {
        foreach (var v in new object[] { 1.5, "text", new MetaObject(0x50000001), new MetaCoordinates(1, -2, 0.5) })
            Assert.Equal(v, MetaValueJson.Decode(MetaValueJson.Encode(v)!));
        Assert.Null(MetaValueJson.Encode(new MetaStopwatch()));
        Assert.Null(MetaValueJson.Decode("{not json"));
    }

    [Fact]
    public void A_broken_file_starts_empty()
    {
        var store = JsonFileMetaVariableStore.ForCharacter(_folder, "S", "C");
        Directory.CreateDirectory(Path.GetDirectoryName(store.Path)!);
        File.WriteAllText(store.Path, "{oops");
        var vars = new MetaVariables(store);
        Assert.False(vars.Persistent.Has("x"));
        vars.Persistent.Set("x", 3.0);
        Assert.Equal(3.0, new MetaVariables(store).Persistent.Get("x"));
    }

    [Fact]
    public void Names_ignore_case_and_touch_creates_zero()
    {
        var vars = new MetaVariables();
        vars.Memory.Set("Stage", 2.0);
        Assert.Equal(2.0, vars.Memory.Get("STAGE"));
        Assert.False(vars.Memory.Touch("new"));
        Assert.Equal(0.0, vars.Memory.Get("new"));
        Assert.True(vars.Memory.Has("new"));
        Assert.Equal(2, vars.Memory.Snapshot().Count);
    }
}
