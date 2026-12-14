using System.Reflection;

namespace DawnOfWar4Vr.XrStereo;

// Some generated Unity value-type getters call a reference-type conversion
// on 'this'. Invoke the existing loader delegate with a local struct copy.
// No address lookup. Reject an absent binding or a changed signature.
internal static class ValueGetter<T> where T: unmanaged
{
    public static Func<T,R> Bind<R>(string name) where R: unmanaged
    {
        var f=typeof(T).GetField(name,BindingFlags.NonPublic|BindingFlags.Static);
        if (f?.GetValue(null) is not Delegate reader)
            throw new MissingFieldException(typeof(T).Name,name);
        var invoke=reader.GetType().GetMethod("Invoke");
        if (invoke==null || invoke.ReturnType!=typeof(R) ||
            invoke.GetParameters().Length!=1 || invoke.GetParameters()[0].ParameterType!=typeof(IntPtr))
            throw new InvalidOperationException($"Unexpected {name} binding");
        var get=invoke.CreateDelegate<Func<IntPtr,R>>(reader);
        unsafe { return value => get((IntPtr)(&value)); }
    }
}
