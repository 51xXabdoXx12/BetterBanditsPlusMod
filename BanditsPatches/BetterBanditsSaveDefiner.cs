using System.Collections.Generic;
using TaleWorlds.SaveSystem;

namespace BetterBandits
{
    public sealed class BetterBanditsSaveDefiner : SaveableTypeDefiner
    {
        public BetterBanditsSaveDefiner()
            : base(1259300000)
        {
        }

        protected override void DefineContainerDefinitions()
        {
            base.DefineContainerDefinitions();

            ConstructContainerDefinition(
                typeof(Dictionary<string, double>));

            ConstructContainerDefinition(
                typeof(Dictionary<string, long>));
        }
    }
}