using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MonoMod.Cil;
using Ruri.Hook.Attributes;
using Ruri.Hook.Utils;

namespace Ruri.Hook.Core
{
    public class HookRegistry
    {
        public void ApplyAttributeHooks(Assembly assembly, string? targetGameName = null, IEnumerable<MethodInfo>? manualMethods = null)
        {
            var bindingFlags = ReflectionExtensions.AnyBindFlag();
            var types = assembly.GetTypes();

            IEnumerable<Type> targetTypes;

            if (!string.IsNullOrEmpty(targetGameName))
            {
                targetTypes = types.Where(t =>
                {
                    var attr = t.GetCustomAttribute<GameHookAttribute>();
                    return attr != null && attr.GameName == targetGameName;
                });
            }
            else
            {
                targetTypes = Enumerable.Empty<Type>();
            }

            var scannedMethods = targetTypes.SelectMany(t => t.GetMethods(bindingFlags));

            var allMethods = manualMethods != null
                ? scannedMethods.Concat(manualMethods).Distinct()
                : scannedMethods;

            ApplyRetargetMethodAttributes(allMethods);
            ApplyRetargetMethodFuncAttributes(allMethods);
            ApplyRetargetMethodCtorFuncAttributes(allMethods);
        }

        public void ApplyTypeHooks(Type type)
        {
            var bindingFlags = ReflectionExtensions.AnyBindFlag();
            var methods = type.GetMethods(bindingFlags);

            ApplyRetargetMethodAttributes(methods);
            ApplyRetargetMethodFuncAttributes(methods);
            ApplyRetargetMethodCtorFuncAttributes(methods);
        }

        public void ApplyManualHooks(IEnumerable<MethodInfo> methods)
        {
            ApplyRetargetMethodAttributes(methods);
            ApplyRetargetMethodFuncAttributes(methods);
            ApplyRetargetMethodCtorFuncAttributes(methods);
        }

        /// <summary>
        /// Every upstream method these hook methods declare as their target, found the way applying them finds it. A
        /// declaration that names nothing in this build is left out: it cannot be applied either.
        /// </summary>
        internal static List<MethodBase> DeclaredSources(IEnumerable<MethodInfo> methods)
        {
            List<MethodBase> found = new();
            foreach (MethodInfo method in methods)
            {
                if (!DeclaresRetarget(method))
                {
                    continue;
                }
                foreach (RetargetMethodAttribute attr in method.GetCustomAttributes<RetargetMethodAttribute>(true))
                {
                    Collect(found, () => ResolveSource(method, attr));
                }
                foreach (RetargetMethodFuncAttribute attr in method.GetCustomAttributes<RetargetMethodFuncAttribute>(true))
                {
                    Collect(found, () => ResolveSource(method, attr));
                }
                foreach (RetargetMethodCtorFuncAttribute attr in method.GetCustomAttributes<RetargetMethodCtorFuncAttribute>(true))
                {
                    Collect(found, () => ResolveSource(attr));
                }
            }
            return found;
        }

        private static bool DeclaresRetarget(MethodInfo method)
        {
            return method.IsDefined(typeof(RetargetMethodAttribute), true) ||
                method.IsDefined(typeof(RetargetMethodFuncAttribute), true) ||
                method.IsDefined(typeof(RetargetMethodCtorFuncAttribute), true);
        }

        private static void Collect(List<MethodBase> found, Func<MethodBase> resolve)
        {
            try
            {
                found.Add(resolve());
            }
            catch
            {
            }
        }

        private void ApplyRetargetMethodAttributes(IEnumerable<MethodInfo> methods)
        {
             var targetMethods = methods.Where(m => m.GetCustomAttributes<RetargetMethodAttribute>(true).Any());

             foreach (var methodDest in targetMethods)
             {
                 var attrs = methodDest.GetCustomAttributes<RetargetMethodAttribute>();
                 foreach (var attr in attrs)
                 {
                     ProcessRetarget(methodDest, attr);
                 }
             }
        }

        private void ProcessRetarget(MethodInfo methodDest, RetargetMethodAttribute attr)
        {
            MethodInfo methodSrc = ResolveSource(methodDest, attr);

            HookBaselines.Verify(methodSrc, HookManager.CurrentScopeId);

            try
            {
                ReflectionExtensions.RetargetCall(methodSrc, methodDest, attr.IsBefore, attr.IsReturn);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"[HookRegistry] Retarget failed: {methodSrc.DeclaringType?.FullName}.{methodSrc.Name} -> " +
                    $"{methodDest.DeclaringType?.FullName}.{methodDest.Name}", ex);
            }
            HookLogger.LogSuccessRaw($"    [+] Hooked {methodSrc.DeclaringType?.Name}.{methodSrc.Name} -> {methodDest.Name}");
        }

        private static MethodInfo ResolveSource(MethodInfo methodDest, RetargetMethodAttribute attr)
        {
            var bindingFlags = ReflectionExtensions.AnyBindFlag();
            MethodInfo? methodSrc;

            var methodName = attr.SourceMethodName;
            if (string.IsNullOrEmpty(methodName))
            {
                methodName = methodDest.Name;
                var prefix = (attr.SourceType?.Name ?? attr.SourceTypeName?.Split('.').Last()) + "_";
                if (methodName.StartsWith(prefix))
                {
                    methodName = methodName.Substring(prefix.Length);
                }
            }

            Type? sourceType = attr.SourceType;
            if (sourceType == null && !string.IsNullOrEmpty(attr.SourceTypeName))
            {
               sourceType = Type.GetType(attr.SourceTypeName);

               if (sourceType == null)
               {
                   foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                   {
                       sourceType = asm.GetType(attr.SourceTypeName);
                       if (sourceType != null) break;
                   }
               }
            }

            if (sourceType == null)
            {
                throw new Exception($"[HookRegistry] Could not resolve source type '{attr.SourceTypeName ?? "null"}'");
            }

            if (attr.MethodParameters == null)
            {
                methodSrc = sourceType.GetMethod(methodName, bindingFlags);
            }
            else
            {
                methodSrc = sourceType.GetMethod(methodName, bindingFlags, attr.MethodParameters)
                    ?? MatchByElementTypes(sourceType, methodName, bindingFlags, attr.MethodParameters);

                if (methodSrc == null && attr.MethodParameters.Length == 0)
                {
                    try
                    {
                        methodSrc = sourceType.GetMethod(methodName, bindingFlags);
                    }
                    catch (AmbiguousMatchException) { }

                    if (methodSrc == null)
                    {
                         methodSrc = FirstOverload(sourceType, methodName, bindingFlags);
                    }
                }
            }

            if (methodSrc == null && string.IsNullOrEmpty(attr.SourceMethodName))
            {
                 if (methodName.Contains("_"))
                 {
                     var relaxedName = methodName.Substring(methodName.IndexOf('_') + 1);
                     try
                     {
                         if (attr.MethodParameters == null)
                         {
                             methodSrc = sourceType.GetMethod(relaxedName, bindingFlags);
                         }
                         else
                         {
                             methodSrc = sourceType.GetMethod(relaxedName, bindingFlags, attr.MethodParameters);
                         }

                         if (methodSrc == null && (attr.MethodParameters == null || attr.MethodParameters.Length == 0))
                         {
                              methodSrc = FirstOverload(sourceType, relaxedName, bindingFlags);
                         }
                     }
                     catch (AmbiguousMatchException) { }

                     if (methodSrc != null)
                     {
                         HookLogger.LogWarning(
                             $"{methodDest.DeclaringType?.Name}.{methodDest.Name} names no target, so '{methodName}' was " +
                             $"relaxed to '{relaxedName}' on {sourceType.Name}. Name the target explicitly, or an upstream " +
                             $"rename will silently bind this hook somewhere else.");
                     }
                 }
            }

            if (methodSrc == null)
                 throw new Exception($"[HookRegistry] Could not find source method {sourceType.Name}.{methodName} (Relaxed lookup also failed)");

            return methodSrc;
        }

        /// <summary>
        /// Pick a method by name alone, saying so when the name is overloaded.
        /// </summary>
        /// <remarks>
        /// Which overload comes first is reflection's business, not ours. Upstream adding an overload can therefore
        /// move a hook onto a different method without anything failing, so the attribute should list parameter types.
        /// </remarks>
        /// <summary>
        /// The overload whose parameters are the declared types once <c>ref</c>/<c>out</c> is looked
        /// through: an attribute cannot spell a by-reference type, so a hook names such an overload
        /// by the element types and this binds it exactly rather than by reflection order.
        /// </summary>
        private static MethodInfo? MatchByElementTypes(Type sourceType, string methodName, BindingFlags bindingFlags, Type[] declared)
        {
            MethodInfo? match = null;
            foreach (MethodInfo candidate in sourceType.GetMethods(bindingFlags))
            {
                if (candidate.Name != methodName)
                {
                    continue;
                }
                ParameterInfo[] parameters = candidate.GetParameters();
                if (parameters.Length != declared.Length)
                {
                    continue;
                }
                bool same = true;
                for (int index = 0; index < parameters.Length && same; index++)
                {
                    Type parameterType = parameters[index].ParameterType;
                    Type element = parameterType.IsByRef ? parameterType.GetElementType()! : parameterType;
                    same = element == declared[index];
                }
                if (!same)
                {
                    continue;
                }
                if (match != null)
                {
                    return null;
                }
                match = candidate;
            }
            return match;
        }

        private static MethodInfo? FirstOverload(Type sourceType, string methodName, BindingFlags bindingFlags)
        {
            MethodInfo[] candidates = sourceType.GetMethods(bindingFlags).Where(m => m.Name == methodName).ToArray();
            if (candidates.Length > 1)
            {
                HookLogger.LogWarning(
                    $"{sourceType.Name}.{methodName} has {candidates.Length} overloads and the hook names none of them, " +
                    $"so the first one reflection returned was taken. List the parameter types in the attribute.");
            }
            return candidates.FirstOrDefault();
        }

        private void ApplyRetargetMethodFuncAttributes(IEnumerable<MethodInfo> methods)
        {
             var targetMethods = methods.Where(m => m.GetCustomAttributes<RetargetMethodFuncAttribute>(true).Any());
             foreach(var methodDest in targetMethods)
             {
                 foreach(var attr in methodDest.GetCustomAttributes<RetargetMethodFuncAttribute>())
                 {
                     MethodInfo methodSrc = ResolveSource(methodDest, attr);

                     HookBaselines.Verify(methodSrc, HookManager.CurrentScopeId);

                     var hookCallback = (Func<ILContext, bool>)Delegate.CreateDelegate(typeof(Func<ILContext, bool>), methodDest);
                     ReflectionExtensions.RetargetCallFunc(hookCallback, methodSrc);
                 }
             }
        }

        private static MethodInfo ResolveSource(MethodInfo methodDest, RetargetMethodFuncAttribute attr)
        {
            var bindingFlags = ReflectionExtensions.AnyBindFlag();

            var methodName = attr.SourceMethodName;
            if (string.IsNullOrEmpty(methodName))
            {
               methodName = methodDest.Name;
               var prefix = attr.SourceType.Name + "_";
               if (methodName.StartsWith(prefix))
               {
                   methodName = methodName.Substring(prefix.Length);
               }
            }

            MethodInfo? methodSrc = null;

            if (attr.MethodParameters != null)
            {
               methodSrc = attr.SourceType.GetMethod(methodName, bindingFlags, attr.MethodParameters)
                   ?? MatchByElementTypes(attr.SourceType, methodName, bindingFlags, attr.MethodParameters);
            }
            if (methodSrc == null)
            {
                try
                {
                   methodSrc = attr.SourceType.GetMethod(methodName, bindingFlags);
                }
                catch (AmbiguousMatchException) { }
            }

            if (methodSrc == null)
            {
                methodSrc = attr.SourceType.GetMethods(bindingFlags).FirstOrDefault(m => m.Name == methodName);
            }

            if (methodSrc == null)
                throw new Exception($"[HookRegistry] Could not find source method {attr.SourceType.Name}.{methodName}");

            return methodSrc;
        }

        private void ApplyRetargetMethodCtorFuncAttributes(IEnumerable<MethodInfo> methods)
        {
             var targetMethods = methods.Where(m => m.GetCustomAttributes<RetargetMethodCtorFuncAttribute>(true).Any());
             foreach(var methodDest in targetMethods)
             {
                 foreach(var attr in methodDest.GetCustomAttributes<RetargetMethodCtorFuncAttribute>())
                 {
                     ConstructorInfo methodSrc = ResolveSource(attr);

                     HookBaselines.Verify(methodSrc, HookManager.CurrentScopeId);

                     var hookCallback = (Func<ILContext, bool>)Delegate.CreateDelegate(typeof(Func<ILContext, bool>), methodDest);
                     ReflectionExtensions.RetargetCallCtorFunc(hookCallback, methodSrc);
                 }
             }
        }

        private static ConstructorInfo ResolveSource(RetargetMethodCtorFuncAttribute attr)
        {
            var bindingFlags = ReflectionExtensions.AnyBindFlag();
            ConstructorInfo? methodSrc = attr.MethodParameters == null
               ? attr.SourceType.GetConstructor(Type.EmptyTypes)
               : attr.SourceType.GetConstructor(bindingFlags, attr.MethodParameters);

            if (methodSrc == null)
                throw new Exception($"[HookRegistry] Could not find source constructor {attr.SourceType.Name}");

            return methodSrc;
        }
    }
}
