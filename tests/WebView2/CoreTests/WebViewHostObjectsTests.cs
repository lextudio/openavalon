using System.Runtime.InteropServices;
using System.Text;
using OpenAvalon.Web.WebView2.Core.Backends;
using Xunit;

namespace OpenAvalon.Web.WebView2.Core.Tests;

/// <summary>What answers the calls of a page for an engine without host objects of its own; the script is checked by the probes.</summary>
public sealed class WebViewHostObjectsTests
{
    [ComVisible(true)]
    public sealed class Box
    {
        public int Number { get; set; } = 7;

        public Box? Inner { get; set; }

        public string ReadOnly => "r";

        [ComVisible(false)]
        public string Hidden => "h";

        public object Foreign => new StringBuilder();

        public object?[] Mixed => [1, "a", null, true, double.NaN, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)];

        public object[] Endless { get; } = new object[1];

        public int Add(int a, int b = 10) => a + b;

        public string Day(DateTime day) => day.ToUniversalTime().ToString("yyyy-MM-dd HH:mm");

        public void Fail() => throw new InvalidOperationException("it failed");
    }

    private readonly WebViewHostObjects _objects = new();
    private readonly Box _box = new() { Inner = new Box { Number = 8 } };

    public WebViewHostObjectsTests()
    {
        _box.Endless[0] = _box.Endless;
        _objects.Add("box", _box);
    }

    private string Ask(string kind, string path, string arguments = "", string target = "\"box\"", string page = "one") =>
        _objects.Answer($$"""{"d":"{{page}}","o":{{target}},"p":[{{path}}],"k":"{{kind}}","a":[{{arguments}}]}""");

    [Theory]
    [InlineData("get", "", "", """{"v":{"$s":true}}""")]
    [InlineData("get", "\"Number\"", "", """{"v":7}""")]
    [InlineData("get", "\"number\"", "", """{"v":7}""")]
    [InlineData("get", "\"Inner\",\"Number\"", "", """{"v":8}""")]
    [InlineData("get", "\"Add\"", "", """{"v":{"$m":true}}""")]
    [InlineData("get", "\"Mixed\"", "", """{"v":[1,"a",null,true,{"$n":"NaN"},{"$d":1767323045000}]}""")]
    [InlineData("call", "\"Add\"", "1", """{"v":11}""")]
    [InlineData("call", "\"Add\"", "1,2.0", """{"v":3}""")]
    [InlineData("call", "\"Day\"", """{"$d":1767323045000}""", """{"v":"2026-01-02 03:04"}""")]
    [InlineData("call", "\"Fail\"", "", """{"e":"it failed"}""")]
    public void Answers(string kind, string path, string arguments, string expected) => Assert.Equal(expected, Ask(kind, path, arguments));

    [Theory]
    [InlineData("get", "\"Hidden\"", "")]
    [InlineData("get", "\"Foreign\"", "")]
    [InlineData("get", "\"Foreign\",\"Length\"", "")]
    [InlineData("get", "\"Endless\"", "")]
    [InlineData("call", "\"GetType\"", "")]
    [InlineData("get", "\"GetType\"", "")]
    [InlineData("call", "\"Add\"", "1.5")]
    [InlineData("call", "\"Add\"", "1,2,3")]
    [InlineData("call", "\"Number\"", "")]
    [InlineData("call", "", "")]
    [InlineData("set", "\"ReadOnly\"", "\"x\"")]
    [InlineData("set", "\"Number\"", "\"x\"")]
    [InlineData("set", "\"Add\"", "1")]
    public void Refuses(string kind, string path, string arguments) => Assert.StartsWith("""{"e":""", Ask(kind, path, arguments));

    [Fact]
    public void SetsAndTakesBack()
    {
        Assert.Equal("""{"v":null}""", Ask("set", "\"Number\"", "9"));
        Assert.Equal(9, _box.Number);
        _objects.IsAllowed = false;
        Assert.StartsWith("""{"e":""", Ask("get", "\"Number\""));
        _objects.IsAllowed = true;
        _objects.Remove("box");
        Assert.StartsWith("""{"e":""", Ask("get", "\"Number\""));
        Assert.Throws<ArgumentException>(() => _objects.Add("no", new StringBuilder()));
    }

    [Fact]
    public void ObjectsOfMembersLiveAsLongAsTheirPage()
    {
        Assert.Equal("""{"v":{"$h":1}}""", Ask("get", "\"Inner\""));
        Assert.Equal("""{"v":8}""", Ask("get", "\"Number\"", target: "1"));
        Ask("release", "", target: "1", page: "another"); // too late: that page is gone
        Assert.Equal("""{"v":8}""", Ask("get", "\"Number\"", target: "1"));
        Ask("release", "", target: "1");
        Assert.StartsWith("""{"e":""", Ask("get", "\"Number\"", target: "1"));

        Assert.Equal("""{"v":{"$h":2}}""", Ask("get", "\"Inner\""));
        Assert.StartsWith("""{"e":""", Ask("get", "\"Number\"", target: "2", page: "two"));
    }

    [Fact]
    public void AnswersAMessageWithAScript()
    {
        Assert.Equal("""answer(5, "{\u0022v\u0022:7}")""", _objects.Receive("5\n" + """{"d":"one","o":"box","p":["Number"],"k":"get","a":[]}""", "answer"));
        Assert.Null(_objects.Receive("0\n" + """{"d":"one","o":1,"k":"release"}""", "answer"));
        Assert.Null(_objects.Receive("nonsense", "answer"));
    }
}
