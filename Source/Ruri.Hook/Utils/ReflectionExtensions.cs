using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using MonoMod.Utils;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

using Ruri.Hook.Core;

namespace Ruri.Hook.Utils
{
    public static class ReflectionExtensions
    {
        #region Generic Judgment

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static BindingFlags AnyBindFlag()
        {
            return BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static BindingFlags PublicInstanceBindFlag()
        {
            return BindingFlags.Public | BindingFlags.Instance;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static BindingFlags PrivateInstanceBindFlag()
        {
            return BindingFlags.NonPublic | BindingFlags.Instance;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static BindingFlags PublicStaticBindFlag()
        {
            return BindingFlags.Public | BindingFlags.Static;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static BindingFlags PrivateStaticBindFlag()
        {
            return BindingFlags.NonPublic | BindingFlags.Static;
        }

        #endregion

        #region Method Reflection

        private static readonly Dictionary<MethodBase, IDisposable> _funcHookedSources = new();
        private static readonly Dictionary<MethodBase, IDisposable> _ctorFuncHookedSources = new();
        private static readonly Dictionary<(MethodBase Source, bool IsBefore, bool IsReturn), IDisposable> _callHookedSources = new();

        public static void ClearAppliedHookGuards()
        {
            _funcHookedSources.Clear();
            _ctorFuncHookedSources.Clear();
            _callHookedSources.Clear();
        }

        private static void SupersedePrevious<TKey>(Dictionary<TKey, IDisposable> registered, TKey key, string srcDescription) where TKey : notnull
        {
            if (registered.Remove(key, out IDisposable? previous))
            {
                HookLogger.LogRaw($"    [!] {srcDescription} already hooked this activation -- superseding the earlier hook");
                previous.Dispose();
            }
        }

        public static void RetargetCallFunc(Func<ILContext, bool> func, MethodInfo srcMethod)
        {
            HookInlining.Require(srcMethod);
            SupersedePrevious(_funcHookedSources, srcMethod, $"{srcMethod.DeclaringType?.Name}.{srcMethod.Name}");

            var hookDest = new ILContext.Manipulator(il =>
            {
                if (!func(il))
                    throw new Exception($"Hook {srcMethod.DeclaringType?.Name}.{srcMethod.Name} Fail");
            });
            var hook = new ILHook(srcMethod, hookDest);
            HookManager.Register(hook);
            _funcHookedSources[srcMethod] = hook;
            HookManager.RegisterCleanup(() => _funcHookedSources.Remove(srcMethod));
            HookLogger.LogSuccessRaw($"    [+] Hooked {srcMethod.DeclaringType?.Name}.{srcMethod.Name} -> {func.Method.Name}");
        }

        public static void RetargetCallCtorFunc(Func<ILContext, bool> func, ConstructorInfo srcMethod)
        {
            HookInlining.Require(srcMethod);
            SupersedePrevious(_ctorFuncHookedSources, srcMethod, $"{srcMethod.DeclaringType?.Name}.{srcMethod.Name}");

            var hookDest = new ILContext.Manipulator(il =>
            {
                if (!func(il))
                    throw new Exception($"Hook {srcMethod.DeclaringType?.Name}.{srcMethod.Name} Fail");
            });
            var hook = new ILHook(srcMethod, hookDest);
            HookManager.Register(hook);
            _ctorFuncHookedSources[srcMethod] = hook;
            HookManager.RegisterCleanup(() => _ctorFuncHookedSources.Remove(srcMethod));
            HookLogger.LogSuccessRaw($"    [+] Hooked {srcMethod.DeclaringType?.Name}.{srcMethod.Name} -> {func.Method.Name}");
        }

        public static void RetargetCall(MethodInfo srcMethod, MethodInfo targetMethod, bool isBefore = true, bool isReturn = true)
        {
            Type[] arguments = ArgumentTypes(srcMethod);
            RequireTypeSafeCall(srcMethod, targetMethod, arguments, isReturn);
            HookInlining.Require(srcMethod);
            var callKey = (srcMethod, isBefore, isReturn);
            SupersedePrevious(_callHookedSources, callKey, $"{srcMethod.DeclaringType?.Name}.{srcMethod.Name}");

            var hookDest = new ILContext.Manipulator(il =>
            {
                var ilCursor = new ILCursor(il);
                Action inject = () =>
                {
                    for (var i = 0; i < arguments.Length; i++)
                    {
                        switch (i)
                        {
                            case 0:
                                ilCursor.Emit(OpCodes.Ldarg_0);
                                continue;
                            case 1:
                                ilCursor.Emit(OpCodes.Ldarg_1);
                                continue;
                            case 2:
                                ilCursor.Emit(OpCodes.Ldarg_2);
                                continue;
                            case 3:
                                ilCursor.Emit(OpCodes.Ldarg_3);
                                continue;
                            default:
                                ilCursor.Emit(OpCodes.Ldarg, i);
                                continue;
                        }
                    }
                    ilCursor.Emit(OpCodes.Call, targetMethod);
                    if (isReturn && targetMethod.ReturnType == typeof(bool) && srcMethod.ReturnType == typeof(void))
                    {
                        var resume = ilCursor.DefineLabel();
                        ilCursor.Emit(OpCodes.Brfalse, resume);
                        ilCursor.Emit(OpCodes.Ret);
                        ilCursor.MarkLabel(resume);
                    }
                    else if (isReturn)
                    {
                        ilCursor.Emit(OpCodes.Ret);
                    }
                    else if (targetMethod.ReturnType != typeof(void))
                    {
                        ilCursor.Emit(OpCodes.Pop);                    }
                    ilCursor.SearchTarget = SearchTarget.Next;
                };

                if (!isBefore) 
                    while (ilCursor.TryGotoNext(MoveType.Before, instr => instr.OpCode == OpCodes.Ret))
                        inject();
                else
                    inject();
            });

            var callHook = new ILHook(srcMethod, hookDest);
            HookManager.Register(callHook);
            _callHookedSources[callKey] = callHook;
            HookManager.RegisterCleanup(() => _callHookedSources.Remove(callKey));
        }

        private static Type[] ArgumentTypes(MethodInfo method)
        {
            IEnumerable<Type> parameters = method.GetParameters().Select(static parameter => parameter.ParameterType);
            if (method.IsStatic)
            {
                return parameters.ToArray();
            }
            Type instance = method.DeclaringType!;
            return parameters.Prepend(instance.IsValueType ? instance.MakeByRefType() : instance).ToArray();
        }

        private static void RequireTypeSafeCall(MethodInfo srcMethod, MethodInfo targetMethod, Type[] arguments, bool isReturn)
        {
            ParameterInfo[] parameters = targetMethod.GetParameters();
            bool returnFits = !isReturn || (targetMethod.ReturnType == typeof(bool) && srcMethod.ReturnType == typeof(void)) || Fits(targetMethod.ReturnType, srcMethod.ReturnType);
            if (targetMethod.IsStatic && parameters.Length == arguments.Length && returnFits && parameters.All(parameter => Fits(arguments[parameter.Position], parameter.ParameterType)))
            {
                return;
            }
            throw new InvalidOperationException(
                $"{targetMethod.DeclaringType?.Name}.{targetMethod.Name} cannot take over {srcMethod.DeclaringType?.Name}.{srcMethod.Name}: " +
                $"it must be static and take ({string.Join(", ", arguments.Select(static argument => argument.Name))})" +
                (isReturn ? $", returning {srcMethod.ReturnType.Name}" : "") +
                ", because the call passes the upstream arguments, its instance first, as they are.");
        }

        private static bool Fits(Type value, Type slot)
        {
            return value.IsValueType || value.IsByRef || value.IsPointer || slot.IsByRef ? value == slot : slot.IsAssignableFrom(value);
        }

        #endregion

        #region Deep Duck Copy

        private static readonly ConcurrentDictionary<Type, FieldInfo[]> _fieldCache = new();

        private class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
            public static readonly ReferenceEqualityComparer Instance = new();
        }

        public static void ClassDeepCopy(object src, object dst)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (dst == null) throw new ArgumentNullException(nameof(dst));

            var context = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
            context[src] = dst;

            DeepCopyFields(src, dst, context);
        }

        private static object? DeepCopy(object? srcObj, Type targetType, Dictionary<object, object> context)
        {
            if (srcObj == null) return null;

            if (context.TryGetValue(srcObj, out var existingDst))
                return existingDst;

            var srcType = srcObj.GetType();

            if (targetType.IsAssignableFrom(srcType) && srcType.IsValueType)
                return srcObj; 
            if (srcType == typeof(string))
                return srcObj; 

            if (srcType.IsArray && targetType.IsArray)
            {
                var srcArray = (Array)srcObj;
                var elementType = targetType.GetElementType()!;
                var length = srcArray.Length;
                var dstArray = Array.CreateInstance(elementType, length);

                context[srcObj] = dstArray; 

                for (var i = 0; i < length; i++)
                {
                    var srcVal = srcArray.GetValue(i);
                    var dstVal = DeepCopy(srcVal, elementType, context);
                    dstArray.SetValue(dstVal, i);
                }
                return dstArray;
            }

            if (typeof(IList).IsAssignableFrom(srcType) && typeof(IList).IsAssignableFrom(targetType))
            {
                var dstList = (IList)(CreateInstance(targetType)!);
                context[srcObj] = dstList;

                var srcList = (IList)srcObj;

                var dstItemType = targetType.IsGenericType
                    ? targetType.GetGenericArguments()[0]
                    : typeof(object);

                foreach (var item in srcList)
                {
                    var convertedItem = DeepCopy(item, dstItemType, context);
                    dstList.Add(convertedItem);
                }
                return dstList;
            }

            if (typeof(IDictionary).IsAssignableFrom(srcType) && typeof(IDictionary).IsAssignableFrom(targetType))
            {
                var dstDict = (IDictionary)(CreateInstance(targetType)!);
                context[srcObj] = dstDict;

                var srcDict = (IDictionary)srcObj;

                var genericArgs = targetType.IsGenericType ? targetType.GetGenericArguments() : new[] { typeof(object), typeof(object) };
                var keyType = genericArgs[0];
                var valueType = genericArgs[1];

                foreach (DictionaryEntry entry in srcDict)
                {
                    var newKey = DeepCopy(entry.Key, keyType, context);
                    var newValue = DeepCopy(entry.Value, valueType, context);
                    dstDict.Add(newKey!, newValue);
                }
                return dstDict;
            }

            var newDstObj = CreateInstance(targetType)!;
            context[srcObj] = newDstObj; 

            DeepCopyFields(srcObj, newDstObj, context);

            return newDstObj;
        }

        private static void DeepCopyFields(object src, object dst, Dictionary<object, object> context)
        {
            var srcType = src.GetType();
            var dstType = dst.GetType();

            var srcFields = GetCachedFields(srcType);
            var dstFields = GetCachedFields(dstType);

            var dstMap = new Dictionary<string, FieldInfo>();
            foreach (var f in dstFields)
                dstMap[f.Name] = f;

            foreach (var srcField in srcFields)
            {
                if (!dstMap.TryGetValue(srcField.Name, out var dstField))
                    continue;

                var srcValue = srcField.GetValue(src);
                var dstValue = DeepCopy(srcValue, dstField.FieldType, context);

                try
                {
                    dstField.SetValue(dst, dstValue);
                }
                catch (Exception)
                {
                }
            }
        }

        private static FieldInfo[] GetCachedFields(Type type)
        {
            return _fieldCache.GetOrAdd(type, t =>
            {
                var fields = new List<FieldInfo>();
                Type? current = t;
                while (current != null && current != typeof(object))
                {
                    fields.AddRange(current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
                    current = current.BaseType;
                }
                return fields.ToArray();
            });
        }

        private static object? CreateInstance(Type type)
        {
            try
            {
                return Activator.CreateInstance(type, true);
            }
            catch
            {
                try
                {
                    return RuntimeHelpers.GetUninitializedObject(type);
                }
                catch
                {
                    return null;
                }
            }
        }

        #endregion
    }
}
