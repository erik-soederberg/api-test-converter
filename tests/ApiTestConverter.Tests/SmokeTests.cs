using System.Reflection;

namespace ApiTestConverter.Tests;

public class SmokeTests
{
    [Fact]
    public void Core_assembly_can_be_loaded()
    {
        var core = Assembly.Load("ApiTestConverter.Core");

        Assert.Equal("ApiTestConverter.Core", core.GetName().Name);
    }
}