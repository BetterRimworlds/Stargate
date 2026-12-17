namespace RimWorld
{
    public static class SocialCardUtility { }
    public class Pawn_PlayerSettings { public Verse.Pawn Master; }
    public class Thought_Memory { public Verse.Pawn otherPawn; }
    public static class PawnRelationDefOf
    {
        public static readonly PawnRelationDef Bond = new PawnRelationDef { defName = "Bond", reflexive = true };
    }
}

namespace RimWorld.Planet
{
    public class World
    {
        private readonly Dictionary<Type, Verse.WorldComponent> components = new();
        public T GetComponent<T>() where T : Verse.WorldComponent
        {
            if (!components.TryGetValue(typeof(T), out var component))
                components[typeof(T)] = component = (T)Activator.CreateInstance(typeof(T), this);
            return (T)component;
        }
    }
}

namespace Verse
{
    public class NeedsTracker { public MoodNeed mood = new MoodNeed(); }
    public class MoodNeed { public Thoughts thoughts = new Thoughts(); }
    public class Thoughts { public MemoryHandler memories = new MemoryHandler(); }
    public class MemoryHandler { public List<RimWorld.Thought_Memory> Memories = new(); }
    public static class TranslationStub
    {
        public static string Translate(this string key) => key == "StargateOffworld" ? "Offworld" : key;
    }
    public class RaceProperties { public bool Humanlike; public bool Animal; }
    public enum LookMode { Deep, Value }
    public static class Scribe_Collections
    {
        public static void Look<TKey, TValue>(
            ref Dictionary<TKey, TValue> dict,
            string label,
            LookMode keyMode,
            LookMode valueMode)
        {
            dict ??= new Dictionary<TKey, TValue>();
        }
    }
    public class WorldComponent
    {
        public WorldComponent(RimWorld.Planet.World world) { }
        public virtual void ExposeData() { }
    }
    public interface IThingHolder
    {
        IThingHolder ParentHolder { get; }
        ThingOwner GetDirectlyHeldThings();
        void GetChildHolders(List<IThingHolder> holders);
    }
    public abstract class ThingOwner
    {
        public abstract bool Remove(Thing thing);
        public abstract int Count { get; }
        public abstract Thing this[int index] { get; }
    }
    public class ThingOwner<T> : ThingOwner, IEnumerable<T> where T : Thing
    {
        public readonly List<T> InnerListForReading = new();
        public ThingOwner(IThingHolder holder, bool oneStackOnly = false, LookMode mode = LookMode.Deep) { }
        public bool Contains(T thing) => InnerListForReading.Contains(thing);
        public bool TryAdd(T thing)
        {
            InnerListForReading.Add(thing);
            thing.holdingOwner = this;
            return true;
        }
        public override int Count => InnerListForReading.Count;
        public override Thing this[int index] => InnerListForReading[index];
        public override bool Remove(Thing thing)
        {
            if (!InnerListForReading.Remove((T)thing)) return false;
            thing.holdingOwner = null;
            return true;
        }
        public IEnumerator<T> GetEnumerator() => InnerListForReading.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
    public static class ThingOwnerUtility
    {
        public static void AppendThingHoldersFromThings(List<IThingHolder> holders, ThingOwner owner) { }
    }
    public static class Scribe_Deep
    {
        private static Pawn[] saved;
        public static bool MissingField;
        public static void Look(ref ThingOwner<Pawn> value, string key, params object[] args)
        {
            if (key != "stargateOffworldTravelers") throw new Exception("Unexpected deep field");
            if (Scribe.mode == LoadSaveMode.Saving) saved = value.ToArray();
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                if (MissingField) { value = null; return; }
                value = new ThingOwner<Pawn>((IThingHolder)args[0]);
                foreach (Pawn pawn in saved) value.TryAdd(pawn);
            }
        }
    }
}

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string method) { }
    }

    public static class AccessTools
    {
        public static Type TypeByName(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType(name);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }

        public static System.Reflection.FieldInfo Field(Type type, string name)
        {
            return type?.GetField(name, System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic);
        }
    }
}
