using XLua;
namespace StarEra.XluaProbe
{
    [LuaCallCSharp] public sealed class ProbeApi
    {
        public string Describe(int health) => "HP " + health;
    }
    [CSharpCallLua] public delegate string LabelBuilder(int health);
}
