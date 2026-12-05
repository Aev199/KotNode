using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

namespace KotNode.AutoCAD
{
    internal static class SupportFaceOptions
    {
        internal static string Label(PlateFace face)
        {
            switch(face)
            {
                case PlateFace.Bottom:return "Низ листа — Z=0";
                case PlateFace.Top:return "Верх листа — Z=t";
                case PlateFace.XMin:return "Боковая — X=0";
                case PlateFace.XMax:return "Боковая — X=L";
                case PlateFace.YMin:return "Боковая — Y=0";
                case PlateFace.YMax:return "Боковая — Y=W";
                case PlateFace.BeamUpperOuter:return "Верхняя полка: снаружи (+Y)";
                case PlateFace.BeamLowerOuter:return "Нижняя полка: снаружи (-Y)";
                case PlateFace.BeamUpperInner:return "Верхняя полка: изнутри (-Y)";
                case PlateFace.BeamLowerInner:return "Нижняя полка: изнутри (+Y)";
                case PlateFace.BeamUpperInnerPositive:return "Верхняя полка: внутри, крыло +X (уклон)";
                case PlateFace.BeamUpperInnerNegative:return "Верхняя полка: внутри, крыло -X (уклон)";
                case PlateFace.BeamLowerInnerPositive:return "Нижняя полка: внутри, крыло +X (уклон)";
                case PlateFace.BeamLowerInnerNegative:return "Нижняя полка: внутри, крыло -X (уклон)";
                case PlateFace.BeamWebPositive:return "Стенка: сторона +X";
                case PlateFace.BeamWebNegative:return "Стенка: сторона -X";
                case PlateFace.PipeOutside:return "Труба: наружная поверхность";
                default:return face.ToString();
            }
        }
        internal static Dictionary<string,string> For(PartDefinition support)
            =>EndPlaneLinks.SupportedFaces(support).ToDictionary(face=>face.ToString(),Label);
    }
}
