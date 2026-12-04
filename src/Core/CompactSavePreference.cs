using System;
namespace KotNode.Core
{
    // ISAVEPERCENT is a registry preference shared by all drawings. Scope it to
    // an explicit save command, and balance nested saves and cancelled commands.
    public sealed class CompactSavePreference
    {
        int depth,previous;
        public static bool IsSave(string command)
        {
            command=(command??"").TrimStart('_','.','+','-').ToUpperInvariant();
            return command=="QSAVE"||command=="SAVE"||command=="SAVEAS";
        }
        public void Begin(Func<int> read,Action<int> write)
        {
            if(depth==0){previous=read();if(previous!=0)write(0);}
            depth++;
        }
        public void End(Func<int> read,Action<int> write)
        {
            if(depth==0)return;
            depth--;
            if(depth==0&&previous!=0&&read()==0)write(previous);
        }
    }
}
