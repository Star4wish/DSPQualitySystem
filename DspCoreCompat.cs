using System;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using DSPCore;

namespace DSPQualitySystem
{
    /// <summary>
    /// [TEMPORARY COMPATIBILITY SHIM / 临时兼容项目，待回滚]
    /// DSPCore 0.3.0 dual-ABI compatibility shim.
    ///
    /// Reason: The DSPCore developer has not yet uploaded the latest DSPCore 0.3.0 build
    /// (refs\DSPCore.dll, AssemblyVersion 0.3.0.0, SHA256 6C438A30..., ModContext.Save.Register)
    /// to R2/Thunderstore. Players currently install R2's DSPModding-DSPCore-0.3.0
    /// (AssemblyVersion 0.0.0.0, SHA256 BB60A6F6..., ModExtensions.Save with SaveOptions.IntoOtherSave).
    /// This shim lets a single DLL run on both ABIs temporarily so players can use the R2 package.
    ///
    /// Rollback procedure (once the latest DSPCore is published on R2):
    ///   1. Delete DspCoreCompat.cs.
    ///   2. Restore direct Mod.Save.Register(load, save) in Plugin.cs.
    ///   3. Restore the Mod.Save.Register(...) assertion in tests\OfflineTests\Checks.MigrationAudit.cs.
    ///   4. Remove the temporary compatibility note from 文档\DSP品质系统-MOD开发文档.md.
    /// </summary>
    internal static class DspCoreCompat
    {
        private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

        private static readonly PropertyInfo SaveProperty;
        private static readonly MethodInfo SaveContextRegister;
        private static readonly MethodInfo R2Save;
        private static readonly PropertyInfo IntoOtherSaveProperty;

        static DspCoreCompat()
        {
            SaveProperty = typeof(ModContext).GetProperty("Save", PublicInstance);
            if (SaveProperty != null)
            {
                SaveContextRegister = SaveProperty.PropertyType.GetMethod(
                    "Register",
                    PublicInstance,
                    null,
                    new[] { typeof(Action<BinaryReader>), typeof(Action<BinaryWriter>), typeof(Action<SaveOptions>) },
                    null);
            }

            MethodInfo[] modExtensionsMethods = typeof(ModExtensions).GetMethods(PublicStatic);
            for (int i = 0; i < modExtensionsMethods.Length; i++)
            {
                MethodInfo method = modExtensionsMethods[i];
                if (!string.Equals(method.Name, "Save", StringComparison.Ordinal))
                {
                    continue;
                }
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 4
                    && ps[0].ParameterType == typeof(ModContext)
                    && ps[1].ParameterType == typeof(Action<BinaryWriter>)
                    && ps[2].ParameterType == typeof(Action<BinaryReader>)
                    && ps[3].ParameterType == typeof(Action<SaveOptions>))
                {
                    R2Save = method;
                    break;
                }
            }

            IntoOtherSaveProperty = typeof(SaveOptions).GetProperty("IntoOtherSave", PublicInstance);
        }

        internal static string SaveAbiName
        {
            get
            {
                if (SaveProperty != null && SaveContextRegister != null)
                {
                    return "ModContext.Save.Register";
                }
                if (R2Save != null)
                {
                    return "ModExtensions.Save";
                }
                return "unavailable";
            }
        }

        /// <summary>
        /// Register sidecar save/load callbacks across both DSPCore 0.3.0 ABIs.
        /// Dev ABI expects (load, save, options); R2 ABI expects (mod, export, import, options).
        /// </summary>
        internal static void RegisterSave(
            ModContext mod,
            Action<BinaryReader> import,
            Action<BinaryWriter> export,
            Action intoOtherSave)
        {
            if (mod == null)
            {
                throw new ArgumentNullException("mod");
            }
            if (import == null)
            {
                throw new ArgumentNullException("import");
            }
            if (export == null)
            {
                throw new ArgumentNullException("export");
            }

            if (SaveProperty != null)
            {
                if (SaveContextRegister == null)
                {
                    throw new InvalidOperationException(
                        "DSPCore compatibility: SaveContext.Register(Action<BinaryReader>,Action<BinaryWriter>,Action<SaveOptions>) was not found.");
                }

                object saveContext = SaveProperty.GetValue(mod, null);
                if (saveContext == null)
                {
                    throw new InvalidOperationException("DSPCore compatibility: ModContext.Save returned null.");
                }

                Action<BinaryReader> load = reader =>
                {
                    if (reader == null)
                    {
                        if (intoOtherSave != null)
                        {
                            intoOtherSave();
                        }
                    }
                    else
                    {
                        import(reader);
                    }
                };

                InvokeUnwrapped(SaveContextRegister, saveContext, new object[] { load, export, null });
                return;
            }

            if (R2Save != null)
            {
                Action<SaveOptions> configure = null;
                if (intoOtherSave != null && IntoOtherSaveProperty != null && IntoOtherSaveProperty.CanWrite)
                {
                    configure = options =>
                    {
                        if (options != null)
                        {
                            IntoOtherSaveProperty.SetValue(options, intoOtherSave, null);
                        }
                    };
                }

                // R2 parameter order: (mod, export, import, configure) — writer first, reader second.
                InvokeUnwrapped(R2Save, null, new object[] { mod, export, import, configure });
                return;
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither ModContext.Save nor "
                + "ModExtensions.Save(ModContext,Action<BinaryWriter>,Action<BinaryReader>,Action<SaveOptions>) was not found.");
        }

        private static object InvokeUnwrapped(MethodInfo method, object target, object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }
}
