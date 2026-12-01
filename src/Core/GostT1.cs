using System;
namespace KotNode.Core
{
    // GOST 11534-75 (Amendment 1), table 10, one-sided non-design T1.
    // e is an upper limit, g is nominal reinforcement. For drawing use eMax.
    // Source: https://files.stroyinf.ru/Data/164/16483.pdf, printed p.13.
    public sealed class GostT1Dimensions
    {
        public double Thickness,BaseThickness,Beta,Gap,EMax,GNominal,BMax;
    }
    public static class GostT1
    {
        public static bool TryGet(double s,double s1,double beta,double b,out GostT1Dimensions d)
        {
            d=null;
            if(!Guard.Finite(s)||!Guard.Finite(s1)||!Guard.Finite(beta)||!Guard.Finite(b)||
                s<1||s>30||s1<.7*s-1e-8||s1>60||beta<91-1e-8||beta>175+1e-8||
                b< -1e-6||b>(s<=2.5?1:3)+1e-6)return false;
            double e;
            // Tabulated integer degree bands are extended to continuous geometry
            // by assigning a fractional angle to the next upper integer band.
            if(beta<=100+1e-8)e=s<=4.5?4:s<=6?6:s<=9?7:s<=15?8:s<=21?9:10;
            else if(s<=2.5)e=5;
            else if(s<=4.5)e=7;
            else if(beta<=110+1e-8)e=.4*s+5;
            else if(beta<=120+1e-8)e=.6*s+5;
            else if(beta<=135+1e-8)e=.9*s+5;
            else e=1.1*s+3;
            d=new GostT1Dimensions{Thickness=s,BaseThickness=s1,Beta=beta,Gap=Math.Max(0,b),
                EMax=e,GNominal=s<=9?3:s<=15?4:5,BMax=s<=2.5?1:3};
            return true;
        }
    }
}
