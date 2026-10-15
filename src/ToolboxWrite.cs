namespace IsvsMcp
{
    /// <summary>Job-building tools. Jobs are only ever written by Vision Suite itself (import_to_vision_suite), so they are signed.</summary>
    public sealed partial class Toolbox
    {
        private void RegisterWriteTools(McpServer server)
        {
            RegisterVisionSuiteTools(server, CellItemSchema());
            RegisterEdgeAiTools(server);
        }

        private static JsonObject CellItemSchema()
        {
            return S.Object(S.Props(
                "cell", S.Str("Address A0..Z399."),
                "formula", S.Str("Expression without leading '=' (e.g. 'ExtractHistogram($A$0,0,0,0,100,100,50,50,0,0)'). May use {Name} references to layout items. Empty string clears the cell."),
                "text", S.Str("Literal text label instead of a formula (stored as 'text)."),
                "name", S.Str("Cell name: letters, digits and _ only, not starting with a digit (e.g. 'Result_PartsFound'). No dots."),
                "enable", Json.Obj("description", "true/false, or a cell reference such as 'P9' to enable conditionally.", "type", Json.Arr("boolean", "string")),
                "style", S.Str("Cell CSS, e.g. '.cell {color:rgba(30,30,30,1.0); background-color:rgba(255,204,0,1.0); font: bold \"Arial\" 9pt ; }'."),
                "graphics_style", S.Str("Graphics style, e.g. 'stroke-width:4'."),
                "state", S.FreeObject("Control state, e.g. {\"max\":255,\"min\":0,\"value\":150} for EditInt.")), "cell");
        }
    }
}
