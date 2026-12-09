using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Builds and caches lightweight runtime IL proxies implementing UBOAT's
    /// IExternalController interface without taking a compile-time dependency on
    /// postprocessingv1. Shared by RadioDirectionFinderController and NavigationBookController
    /// so RadioDFStopControllerPatch automatically protects every mod camera station.
    /// </summary>
    internal static class ExternalCameraProxyFactory
    {
        private const string ExternalInterfaceName = "UBOAT.Game.Scene.Camera.ExternalControllers.IExternalController";

        private static readonly object SyncLock = new object();
        private static readonly Dictionary<Type, Type> ProxyTypesByController = new Dictionary<Type, Type>();
        private static readonly HashSet<Type> KnownProxyTypes = new HashSet<Type>();

        private static MethodInfo setExternalCameraControllerMethod;
        private static bool setExternalLookupDone;

        internal static object CreateProxy(object controller)
        {
            if (controller == null)
                return null;
            Type proxyType = EnsureProxyType(controller.GetType());
            return proxyType != null ? System.Activator.CreateInstance(proxyType, new object[] { controller }) : null;
        }

        internal static bool IsKnownProxy(object externalController)
        {
            if (externalController == null)
                return false;
            lock (SyncLock)
                return KnownProxyTypes.Contains(externalController.GetType());
        }

        internal static void ActivateExternalCamera(
            GameMainCamera mainCamera,
            object proxy,
            PlayableCharacter character,
            CameraTransitionType transitionType)
        {
            if (mainCamera == null || proxy == null || character == null)
                return;
            MethodInfo method = GetSetExternalCameraMethod();
            method?.Invoke(mainCamera, new object[] { proxy, character, transitionType });
        }

        private static MethodInfo GetSetExternalCameraMethod()
        {
            if (setExternalLookupDone)
                return setExternalCameraControllerMethod;
            setExternalLookupDone = true;

            MethodInfo[] methods = typeof(GameMainCamera).GetMethods(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == "SetExternalCameraController" && methods[i].GetParameters().Length == 3)
                {
                    setExternalCameraControllerMethod = methods[i];
                    break;
                }
            }
            return setExternalCameraControllerMethod;
        }

        private static Type EnsureProxyType(Type controllerType)
        {
            lock (SyncLock)
            {
                Type cached;
                if (ProxyTypesByController.TryGetValue(controllerType, out cached))
                    return cached;

                Type built = BuildProxyType(controllerType);
                ProxyTypesByController[controllerType] = built;
                if (built != null)
                    KnownProxyTypes.Add(built);
                return built;
            }
        }

        private static Type BuildProxyType(Type controllerType)
        {
            Type ifaceType = typeof(GameMainCamera).Assembly.GetType(ExternalInterfaceName, false);
            if (ifaceType == null)
                return null;

            string suffix = Guid.NewGuid().ToString("N");
            AssemblyBuilder asm = AppDomain.CurrentDomain.DefineDynamicAssembly(
                new AssemblyName("RadioNavExtCamProxyAsm_" + suffix), AssemblyBuilderAccess.Run);
            ModuleBuilder mod = asm.DefineDynamicModule("RadioNavExtCamProxyMod");
            TypeBuilder tb = mod.DefineType(
                "RadioNavExternalProxy_" + controllerType.Name + "_" + suffix,
                TypeAttributes.Public | TypeAttributes.Sealed,
                typeof(object),
                new Type[] { ifaceType });

            FieldBuilder targetField = tb.DefineField(
                "target",
                controllerType,
                FieldAttributes.Private | FieldAttributes.InitOnly);

            EmitConstructor(tb, controllerType, targetField);
            EmitInterfaceMethods(tb, ifaceType, controllerType, targetField);
            return tb.CreateType();
        }

        private static void EmitConstructor(TypeBuilder tb, Type controllerType, FieldBuilder targetField)
        {
            ConstructorBuilder ctor = tb.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new Type[] { controllerType });
            ConstructorInfo objCtor = typeof(object).GetConstructor(Type.EmptyTypes);

            ILGenerator il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            if (objCtor != null)
                il.Emit(OpCodes.Call, objCtor);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, targetField);
            il.Emit(OpCodes.Ret);
        }

        private static void EmitInterfaceMethods(
            TypeBuilder tb,
            Type ifaceType,
            Type controllerType,
            FieldBuilder targetField)
        {
            MethodInfo[] own = ifaceType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < own.Length; i++)
                EmitMethodForwarder(tb, own[i], controllerType, targetField);

            Type[] parents = ifaceType.GetInterfaces();
            for (int i = 0; i < parents.Length; i++)
            {
                MethodInfo[] parentMethods = parents[i].GetMethods(BindingFlags.Public | BindingFlags.Instance);
                for (int j = 0; j < parentMethods.Length; j++)
                    EmitMethodForwarder(tb, parentMethods[j], controllerType, targetField);
            }
        }

        private static void EmitMethodForwarder(
            TypeBuilder tb,
            MethodInfo ifaceMethod,
            Type controllerType,
            FieldBuilder targetField)
        {
            const MethodAttributes attrs =
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot | MethodAttributes.HideBySig;
            MethodBuilder mb = tb.DefineMethod(ifaceMethod.Name, attrs);
            GenericTypeParameterBuilder[] genParams = DefineGenericArgsIfNeeded(mb, ifaceMethod);

            ParameterInfo[] pars = ifaceMethod.GetParameters();
            Type[] paramTypes = new Type[pars.Length];
            for (int i = 0; i < pars.Length; i++)
                paramTypes[i] = SubstituteGenericArgs(pars[i].ParameterType, genParams);

            Type returnType = SubstituteGenericArgs(ifaceMethod.ReturnType, genParams);
            mb.SetReturnType(returnType);
            mb.SetParameters(paramTypes);

            ILGenerator il = mb.GetILGenerator();
            if (ifaceMethod.Name == "get_PostProcessingProfile" || genParams != null)
            {
                EmitDefaultReturn(il, returnType);
                tb.DefineMethodOverride(mb, ifaceMethod);
                return;
            }

            MethodInfo impl = controllerType.GetMethod(
                ifaceMethod.Name, BindingFlags.Public | BindingFlags.Instance, null, paramTypes, null);

            if (impl != null)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, targetField);
                for (int i = 0; i < paramTypes.Length; i++)
                    EmitLdarg(il, i + 1);
                il.Emit(OpCodes.Callvirt, impl);
                il.Emit(OpCodes.Ret);
            }
            else
            {
                EmitDefaultReturn(il, returnType);
            }

            tb.DefineMethodOverride(mb, ifaceMethod);
        }

        private static GenericTypeParameterBuilder[] DefineGenericArgsIfNeeded(MethodBuilder mb, MethodInfo ifaceMethod)
        {
            if (!ifaceMethod.IsGenericMethodDefinition)
                return null;
            Type[] origArgs = ifaceMethod.GetGenericArguments();
            string[] names = new string[origArgs.Length];
            for (int i = 0; i < origArgs.Length; i++)
                names[i] = origArgs[i].Name;
            return mb.DefineGenericParameters(names);
        }

        private static Type SubstituteGenericArgs(Type type, GenericTypeParameterBuilder[] genParams)
        {
            if (genParams == null)
                return type;
            if (type.IsGenericParameter)
                return genParams[type.GenericParameterPosition];
            if (type.IsArray)
                return SubstituteGenericArgs(type.GetElementType(), genParams).MakeArrayType();
            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                Type[] args = type.GetGenericArguments();
                for (int i = 0; i < args.Length; i++)
                    args[i] = SubstituteGenericArgs(args[i], genParams);
                return type.GetGenericTypeDefinition().MakeGenericType(args);
            }
            return type;
        }

        private static void EmitLdarg(ILGenerator il, int index)
        {
            if (index == 1)
                il.Emit(OpCodes.Ldarg_1);
            else if (index == 2)
                il.Emit(OpCodes.Ldarg_2);
            else if (index == 3)
                il.Emit(OpCodes.Ldarg_3);
            else
                il.Emit(OpCodes.Ldarg_S, (byte)index);
        }

        private static void EmitDefaultReturn(ILGenerator il, Type returnType)
        {
            if (returnType == typeof(void))
            {
                il.Emit(OpCodes.Ret);
                return;
            }
            if (returnType == typeof(bool))
            {
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
                return;
            }
            LocalBuilder loc = il.DeclareLocal(returnType);
            il.Emit(OpCodes.Ldloca, loc);
            il.Emit(OpCodes.Initobj, returnType);
            il.Emit(OpCodes.Ldloc, loc);
            il.Emit(OpCodes.Ret);
        }
    }
}
