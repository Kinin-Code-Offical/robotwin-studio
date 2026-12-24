using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [xacro-python] A xacro is macros around Python expressions. What each line below should give was asked of the tool that
    /// defines the format (xacro 2.2.0 on Python 3); 583 files of public robot descriptions were compared with it the same way, outside the tests.
    /// </summary>
    public class XacroTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-xacro-" + Guid.NewGuid().ToString("N"));

        public XacroTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        private string Write(string name, string text)
        {
            string path = Path.Combine(_dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        private static string Robot(string body, string uri = "http://www.ros.org/wiki/xacro") => "<robot name='r' xmlns:xacro='" + uri + "'>" + body + "</robot>";

        private string Expanded(string body, Dictionary<string, string>? args = null) => Rows(Xacro.Expand(Write("robot.xacro", Robot(body)), args, out _).Root!);

        /// <summary>What is in an element, on one line: tag, attributes in order of their names, what is inside in brackets.</summary>
        private static string Rows(XElement e) => string.Join(", ", e.Nodes().Select(n => n switch
        {
            XElement c => c.Name.LocalName + string.Concat(c.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal).Select(a => " " + a.Name.LocalName + "=" + a.Value)) + (Rows(c) is { Length: > 0 } inner ? "(" + inner + ")" : ""),
            XText t => t.Value.Trim(),
            _ => "",
        }).Where(s => s.Length > 0));

        [Theory]
        [InlineData("-30 % 360", "330")]
        [InlineData("7 % -3", "-2")]
        [InlineData("-7.5 % 2", "0.5")]
        [InlineData("-7 // 2", "-4")]
        [InlineData("7 / 2", "3.5")]
        [InlineData("4 / 2", "2.0")]
        [InlineData("6 // 2", "3")]
        [InlineData("2 ** 3 ** 2", "512")]
        [InlineData("-2 ** 2", "-4")]
        [InlineData("2 ** -1", "0.5")]
        [InlineData("2 * 3.0", "6.0")]
        [InlineData("1.0", "1.0")]
        [InlineData("1e-7", "1e-07")]
        [InlineData("1e22", "1e+22")]
        [InlineData("123456789012", "123456789012")]
        [InlineData("0.1 + 0.2", "0.30000000000000004")]
        [InlineData("-0.0", "-0.0")]
        [InlineData("0 < 1 < 2", "True")]
        [InlineData("3 > 2 > 2", "False")]
        [InlineData("1 == 1.0", "True")]
        [InlineData("'left' if side == 1 else 'right'", "left")]
        [InlineData("0 or 5", "5")]
        [InlineData("'' or 'x'", "x")]
        [InlineData("1 and 2", "2")]
        [InlineData("not 0", "True")]
        [InlineData("None is None", "True")]
        [InlineData("'a' in ['a', 'b']", "True")]
        [InlineData("'c' not in 'ab'", "True")]
        [InlineData("5 & 3", "1")]
        [InlineData("6 | 1", "7")]
        [InlineData("6 ^ 3", "5")]
        [InlineData("1 << 3", "8")]
        [InlineData("~1", "-2")]
        [InlineData("0x10", "16")]
        [InlineData("[1, 2, 3][-1]", "3")]
        [InlineData("[1, 2, 3][0:2]", "[1, 2]")]
        [InlineData("'abc'[::-1]", "cba")]
        [InlineData("[x * 2 for x in [1, 2, 3] if x != 2]", "[2, 6]")]
        [InlineData("[a + b for a, b in python.zip([1, 2], [3, 4])]", "[4, 6]")]
        [InlineData("sorted([3, 1, 2], reverse=True)", "[3, 2, 1]")]
        [InlineData("len('abc')", "3")]
        [InlineData("min([3, 1, 2])", "1")]
        [InlineData("max(1, 2.5)", "2.5")]
        [InlineData("python.sum([1, 2, 3])", "6")]
        [InlineData("list(range(3))", "[0, 1, 2]")]
        [InlineData("[1, 2] + [3]", "[1, 2, 3]")]
        [InlineData("[1, 2] == [1, 2]", "True")]
        [InlineData("round(2.5)", "2")]
        [InlineData("round(3.5)", "4")]
        [InlineData("round(2.675, 2)", "2.67")]
        [InlineData("round(0.125, 2)", "0.12")]
        [InlineData("floor(-2.5)", "-3")]
        [InlineData("ceil(2.1)", "3")]
        [InlineData("int(-3.7)", "-3")]
        [InlineData("int('12')", "12")]
        [InlineData("float('2')", "2.0")]
        [InlineData("str(3.0)", "3.0")]
        [InlineData("bool('')", "False")]
        [InlineData("hypot(3, 4)", "5.0")]
        [InlineData("log10(1000)", "3.0")]
        [InlineData("math.pi", "3.141592653589793")]
        [InlineData("degrees(pi)", "180.0")]
        [InlineData("atan2(1, -1)", "2.356194490192345")]
        [InlineData("copysign(1, -2)", "-1.0")]
        [InlineData("trunc(-2.5)", "-2")]
        [InlineData("'%d_%s' % (3, 'a')", "3_a")]
        [InlineData("'%.2f' % 0.125", "0.12")]
        [InlineData("'%05.1f|%-4s|%+d' % (2.25, 'ab', 7)", "002.2|ab  |+7")]
        [InlineData("'%g' % 0.00001234", "1.234e-05")]
        [InlineData("'a' * 3", "aaa")]
        [InlineData("'a_b'.upper()", "A_B")]
        [InlineData("'fl_wheel'.split('_')[1]", "wheel")]
        [InlineData("'0.1 0.2 0.3'.split()", "['0.1', '0.2', '0.3']")]
        [InlineData("' x '.strip()", "x")]
        [InlineData("'a,b'.replace(',', '-')", "a-b")]
        [InlineData("'-'.join(['a', 'b'])", "a-b")]
        [InlineData("'abc'.startswith('ab')", "True")]
        [InlineData("\"it's\"", "it's")]
        [InlineData("dict(a=1, b=2.5)['b']", "2.5")]
        [InlineData("list(python.set([1, 1, 2]) - python.set([2]))", "[1]")]
        [InlineData("fmt.format(name='j', n=3, x=0.5)", "j_03|0.500")]
        [InlineData("list(map(lambda v: v * 2, [1, 2]))", "[2, 4]")]
        public void AnExpressionGivesWhatPythonGives(string expression, string value) =>
            Assert.Equal(value, Evaluated(expression));

        private string Evaluated(string expression)
        {
            var root = new XElement("robot", new XAttribute(XNamespace.Xmlns + "xacro", "http://www.ros.org/wiki/xacro"));
            XNamespace x = "http://www.ros.org/wiki/xacro";
            root.Add(new XElement(x + "property", new XAttribute("name", "side"), new XAttribute("value", "1")));
            root.Add(new XElement(x + "property", new XAttribute("name", "fmt"), new XAttribute("value", "{name}_{n:02d}|{x:.3f}")));
            root.Add(new XElement("link", new XAttribute("v", "${" + expression + "}")));
            string path = Path.Combine(_dir, "ifade.xacro");
            new XDocument(root).Save(path);
            return Xacro.Expand(path, null, out _).Root!.Element("link")!.Attribute("v")!.Value;
        }

        [Theory]
        // A property is worked out when it is used, with the values of then.
        [InlineData(@"<xacro:property name='a' value='${b * 2}'/><xacro:property name='b' value='3'/><l v='${a}'/>",
            @"l v=6")]
        // … unless it is told not to be lazy.
        [InlineData(@"<xacro:property name='b' value='3'/><xacro:property name='a' value='${b * 2}' lazy_eval='false'/><xacro:property name='b' value='5'/><l v='${a}'/>",
            @"l v=6")]
        // A macro's own properties stay in it; parent and global go out.
        [InlineData(@"<xacro:property name='x' value='1'/><xacro:macro name='m'><xacro:property name='x' value='2'/><xacro:property name='p' value='3' scope='parent'/><xacro:property name='g' value='4' scope='global'/><l v='${x}'/></xacro:macro><xacro:m/><l v='${x} ${p} ${g}'/>",
            @"l v=2, l v=1 3 4")]
        // A macro sees what its caller has.
        [InlineData(@"<xacro:macro name='inner'><l v='${side}'/></xacro:macro><xacro:macro name='outer' params='side'><xacro:inner/></xacro:macro><xacro:outer side='left'/><xacro:outer side='right'/>",
            @"l v=left, l v=right")]
        // A block is worked out where it was written.
        [InlineData(@"<xacro:property name='n' value='dis'/><xacro:macro name='m' params='n *o'><j n='${n}'><xacro:insert_block name='o'/></j></xacro:macro><xacro:m n='ic'><origin v='${n}'/></xacro:m>",
            @"j n=ic(origin v=dis)")]
        // Two stars give what is in the block.
        [InlineData(@"<xacro:macro name='m' params='**o'><j><xacro:insert_block name='o'/></j></xacro:macro><xacro:m><o><a v='1'/><b v='2'/></o></xacro:m>",
            @"j(a v=1, b v=2)")]
        // A parameter taken from outside, with and without one to fall back on.
        [InlineData(@"<xacro:property name=""r"" value=""0.4""/><xacro:macro name=""m"" params=""r:=^ w:=^|0.1 q:=^|'a b'""><l v=""${r} ${w} ${q}""/></xacro:macro><xacro:m/><xacro:property name=""w"" value=""0.2""/><xacro:m r=""7""/>",
            @"l v=0.4 0.1 a b, l v=7 0.2 a b")]
        // Defaults: one with spaces, one worked out, one of another parameter.
        [InlineData(@"<xacro:property name=""h"" value=""10""/><xacro:macro name=""m"" params=""xyz:='0 0 1' h:=${2 * 0.05} k:=${h * 2}""><l v=""${xyz}|${h}|${k}""/></xacro:macro><xacro:m/><xacro:m h=""1""/>",
            @"l v=0 0 1|0.1|20, l v=0 0 1|1|20")]
        // Conditions by number, word and expression.
        [InlineData(@"<xacro:property name='s' value='-1'/><xacro:if value='0'><l v='a'/></xacro:if><xacro:if value='${s == -1}'><l v='b'/></xacro:if><xacro:unless value='false'><l v='c'/></xacro:unless><xacro:if value='${1 - 1}'><l v='d'/></xacro:if><xacro:if value='${s}'><l v='e'/></xacro:if>",
            @"l v=b, l v=c, l v=e")]
        // A doubled dollar is one that stays.
        [InlineData(@"<xacro:property name='x' value='1'/><l v='$${x} ${x}$$ $$(arg a)'/>",
            @"l v=${x} 1$$ $(arg a)")]
        // A name made up, a call by a name, an attribute added.
        [InlineData(@"<xacro:macro name='arm_left' params='n'><l v='${n}'/></xacro:macro><xacro:property name='side' value='left'/><xacro:call macro='arm_${side}' n='5'/><xacro:element xacro:name='${side}_link' v='2'/><j><xacro:attribute name='k' value='${1 + 1}'/></j>",
            @"l v=5, left_link v=2, j k=2")]
        // A property that is a block.
        [InlineData(@"<xacro:property name='b'><origin v='${1 + 2}'/></xacro:property><l><xacro:insert_block name='b'/></l><l><xacro:insert_block name='b'/></l>",
            @"l(origin v=3), l(origin v=3)")]
        // A default does not overwrite, a removed one is gone.
        [InlineData(@"<xacro:property name='a' value='1'/><xacro:property name='a' default='2'/><xacro:property name='b' default='3'/><xacro:property name='a2' value='9'/><xacro:property name='a2' remove='true'/><xacro:property name='a2' default='8'/><l v='${a} ${b} ${a2}'/>",
            @"l v=1 3 8")]
        // Numbers written as numbers, words left as words.
        [InlineData(@"<xacro:property name=""a"" value=""010.50""/><xacro:property name=""b"" value=""1_000""/><xacro:property name=""c"" value=""'5'""/><xacro:property name=""d"" value=""true""/><xacro:property name=""e"" value="" 7 ""/><l v=""${a}|${b}|${c}|${d}|${e}|${[a, b, c, d, e]}""/>",
            @"l v=10.5|1_000|5|True|7|[10.5, '1_000', 5, True, 7]")]
        // A macro that calls itself.
        [InlineData(@"<xacro:macro name='chain' params='i n'><xacro:if value='${i &lt; n}'><l v='${i}'/><xacro:chain i='${i + 1}' n='${n}'/></xacro:if></xacro:macro><xacro:chain i='0' n='4'/>",
            @"l v=0, l v=1, l v=2, l v=3")]
        // A macro written twice: the later one counts from there on.
        [InlineData(@"<xacro:macro name='m'><l v='1'/></xacro:macro><xacro:m/><xacro:macro name='m'><l v='2'/></xacro:macro><xacro:m/>",
            @"l v=1, l v=2")]
        // A list walked by a macro that forwards the rest.
        [InlineData(@"<xacro:macro name=""each"" params=""items""><xacro:if value=""${len(items) > 0}""><l v=""${items[0]}""/><xacro:each items=""${items[1:]}""/></xacro:if></xacro:macro><xacro:each items=""${['a', 'b', 'c']}""/>",
            @"l v=a, l v=b, l v=c")]
        // Text between elements is filled in too.
        [InlineData(@"<xacro:property name='t' value='/arm'/><p>${t}/state</p>",
            @"p(/arm/state)")]
        public void AFileOpensAsTheFormatSays(string body, string result) => Assert.Equal(result, Expanded(body));

        /// <summary>A mistake in the file is said, in the program's language and in English, never a value made up for it.</summary>
        [Theory]
        [InlineData("1 / 0", "divides by zero")]
        [InlineData("5 % 0", "divides by zero")]
        [InlineData("1 + 'a'", "can't be done with these values")]
        [InlineData("nothing_like_it", "isn't defined")]
        [InlineData("open('x')", "isn't defined")]
        [InlineData("'a'.encode()", "isn't supported")]
        [InlineData("[1, 2][5]", "is outside the list")]
        [InlineData("dict(a=1)['b']", "there is no key")]
        [InlineData("int('a')", "isn't a whole number")]
        [InlineData("float('a')", "isn't a number")]
        [InlineData("sqrt(-1)", "can't be worked out")]
        [InlineData("[x for x in 5]", "isn't a list")]
        [InlineData("1 +", "incomplete expression")]
        [InlineData("(1", "missing ')'")]
        [InlineData("'a", "unclosed string")]
        [InlineData("'a' * 10 ** 9", "is too large")]
        [InlineData("[x for x in range(10 ** 9)]", "is too large")]
        public void AWrongExpressionIsRefused(string expression, string english)
        {
            var told = Told.Of(Assert.Throws<InvalidDataException>(() => Evaluated(expression)));
            Assert.Contains(english, told.English);
            Assert.NotEqual(told.Turkish, told.English);
        }

        [Fact]
        public void BracketsAThousandDeepDoNotBringTheProgramDown() =>
            Assert.Throws<InvalidDataException>(() => Evaluated(new string('(', 200_000) + "1" + new string(')', 200_000)));

        /// <summary>A macro given something it has no parameter for says so; a property that needs itself is refused.</summary>
        [Fact]
        public void WhatAMacroDoesNotTakeIsSaid()
        {
            string file = Write("a.xacro", Robot("<xacro:macro name='wheel' params='r'><l v='${r}'/></xacro:macro><xacro:wheel r='2' radius='3'/>"));
            Assert.Equal("l v=2", Rows(Xacro.Expand(file, null, out var notes).Root!));
            Assert.Contains(notes, n => n.Contains("'radius'"));
            Assert.Contains("refers to itself", Told.Of(Assert.Throws<InvalidDataException>(() => Expanded("<xacro:property name='a' value='${b}'/><xacro:property name='b' value='${a}'/><l v='${a}'/>"))).English);
        }

        /// <summary>
        /// The macros and properties of a file taken in under a name of its own; a file it names beside itself; and the
        /// addresses that robots in the field put behind the prefix.
        /// </summary>
        [Theory]
        [InlineData("http://www.ros.org/wiki/xacro")]
        [InlineData("http://ros.org/wiki/xacro")]
        [InlineData("http://wiki.ros.org/xacro")]
        [InlineData("https://playerstage.sourceforge.net/gazebo/xmlschema/#interface")]
        public void AFileTakenInUnderANameKeepsItsOwn(string uri)
        {
            Write("parts/sizes.xacro", Robot("<xacro:property name='r' value='0.04'/>", uri));
            Write("parts/wheel.xacro", Robot("<xacro:include filename='sizes.xacro'/><xacro:property name='w' value='${r / 2}'/><xacro:macro name='wheel' params='n'><link name='${n}' v='${w}'/></xacro:macro>", uri));
            string file = Write("robot.xacro", Robot("<xacro:property name='w' value='9'/><xacro:include filename='parts/wheel.xacro' ns='tyre'/><xacro:tyre.wheel n='a'/><l v='${w} ${tyre.r}'/>", uri));
            Assert.Equal("link name=a v=0.02, l v=9 0.04", Rows(Xacro.Expand(file, null, out var notes).Root!));
            Assert.Empty(notes);
        }

        /// <summary>
        /// A package is known by the name in its package.xml, not by its folder's; it may lie in a repository beside this one or
        /// in a folder given; and a folder whose name starts with t or n is not a tab or a new line in an expression.
        /// </summary>
        [Fact]
        public void APackageIsFoundByItsNameWhereverItLies()
        {
            Write("ws/arm_repo/description/package.xml", "<package><name>arm_description</name></package>");
            Write("ws/tools_repo/new_tool/package.xml", "<package><name>tool_description</name></package>");
            Write("ws/tools_repo/new_tool/config/tcp.yaml", "count: 3\nlength: 3.0\ntilt: !degrees 180\nreach: !millimeters 250\n");
            Write("ws/tools_repo/new_tool/urdf/tool.xacro", Robot("<xacro:macro name='tool'><xacro:property name='c' value=\"${xacro.load_yaml('$(find tool_description)/config/tcp.yaml')}\"/><l v=\"${c['count']} ${c['length']} ${c.tilt} ${c.reach}\"/></xacro:macro>"));
            string file = Write("ws/arm_repo/description/urdf/arm.xacro", Robot("<xacro:include filename='$(find tool_description)/urdf/tool.xacro'/><xacro:tool/>"));
            Assert.Equal("l v=3 3.0 3.141592653589793 0.25", Rows(Xacro.Expand(file, null, out var notes).Root!));
            Assert.Empty(notes);

            Write("elsewhere/far/package.xml", "<package><name>far_away</name></package>");
            Write("elsewhere/far/x.xacro", Robot("<l v='1'/>"));
            string other = Write("ws/arm_repo/description/urdf/b.xacro", Robot("<xacro:include filename='$(find far_away)/x.xacro'/>"));
            Assert.Equal("l v=1", Rows(Xacro.Expand(other, null, out _, new[] { Path.Combine(_dir, "elsewhere") }).Root!));
        }

        /// <summary>
        /// [api] world.edit's add_urdf gives a xacro its arguments and the folders its packages are in; a file that can't be
        /// opened without them is refused with the ones it takes, and one it does not take is said.
        /// </summary>
        [Fact]
        public void TheApiGivesAXacroItsArgumentsAndPackages()
        {
            static JsonObject Send(ApiSession s, string method, JsonObject args) => JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!.AsObject();
            Write("elsewhere/sizes/package.xml", "<package><name>sizes</name></package>");
            Write("elsewhere/sizes/s.xacro", Robot("<xacro:property name='sizes' value='${dict(small=0.1, big=0.4)}'/>"));
            string file = Write("robot.xacro", Robot("<xacro:arg name='kind'/><xacro:arg name='colour' default='red'/><xacro:include filename='$(find sizes)/s.xacro'/><xacro:property name='s' value=\"${sizes['$(arg kind)']}\"/>"
                + "<link name='$(arg kind)_box'><visual><geometry><box size='${s} ${s} ${s}'/></geometry></visual></link>"));

            using var s = new ApiSession();
            Assert.Null(Send(s, "world.load", new JsonObject { ["example"] = "empty", ["firmware"] = false })["error"]);
            JsonObject Add(JsonNode? args, JsonNode? packages)
            {
                var op = new JsonObject { ["op"] = "add_urdf", ["path"] = file };
                if (args != null) op["args"] = args;
                if (packages != null) op["packages"] = packages;
                return Send(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(op) });
            }

            JsonArray Folder() => new JsonArray(Path.Combine(_dir, "elsewhere"));
            string refused = Add(null, Folder())["error"]!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            Assert.Contains("it takes args: kind, colour", refused);
            Assert.NotNull(Add(new JsonArray("big"), Folder())["error"]);
            Assert.NotNull(Add(new JsonObject { ["kind"] = new JsonArray(1) }, Folder())["error"]);
            Assert.NotNull(Add(new JsonObject { ["kind"] = "big" }, new JsonArray(Path.Combine(_dir, "nowhere")))["error"]);

            var made = Add(new JsonObject { ["kind"] = "big", ["size"] = 3 }, Folder());
            Assert.True(made["error"] == null, made["error"]?.ToJsonString());
            Assert.Contains("'size'", made["result"]!["warnings"]!.ToJsonString().Replace("\\u0027", "'"));
            var part = ((WorldRunner)s.Runner!).World.Find((string)made["result"]!["ids"]![0]!)!;
            Assert.Equal("big_box", part.Name);
            var box = MeshModel.FromEmbedded(part.Mesh!).Bounds;
            Assert.Equal(0.4, box.Max.X - box.Min.X, 6);
        }
    }
}
