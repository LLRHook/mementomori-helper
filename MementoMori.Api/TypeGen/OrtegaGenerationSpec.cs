using System;
using System.Linq;
using TypeGen.Core.SpecGeneration;
using MementoMori.Ortega.Share.Data.ApiInterface;

namespace MementoMori.Api.TypeGen
{
    /// <summary>
    /// TypeGen Generation Spec for Ortega API types
    /// Automatically generates TypeScript definitions for all Ortega Request and Response types
    /// </summary>
    public class OrtegaGenerationSpec : GenerationSpec
    {
        public override void OnBeforeGeneration(OnBeforeGenerationArgs args)
        {
            // Get the Ortega assembly
            var ortegaAssembly = typeof(ApiRequestBase).Assembly;

            // Generate all Request types
            var requestTypes = ortegaAssembly.GetTypes()
                .Where(t => t.IsClass 
                    && !t.IsAbstract 
                    && IsValidType(t)
                    && t.IsSubclassOf(typeof(ApiRequestBase))
                    && t.Namespace != null
                    && t.Namespace.StartsWith("MementoMori.Ortega.Share.Data.ApiInterface"));

            foreach (var type in requestTypes)
            {
                AddClass(type);
            }

            // Generate all Response types
            var responseTypes = ortegaAssembly.GetTypes()
                .Where(t => t.IsClass 
                    && !t.IsAbstract
                    && IsValidType(t)
                    && t.IsSubclassOf(typeof(ApiResponseBase))
                    && t.Namespace != null
                    && t.Namespace.StartsWith("MementoMori.Ortega.Share.Data.ApiInterface"));

            foreach (var type in responseTypes)
            {
                AddClass(type);
            }

            // Generate related data types (types referenced by Request/Response)
            var dataTypes = ortegaAssembly.GetTypes()
                .Where(t => t.IsClass 
                    && !t.IsAbstract
                    && IsValidType(t)
                    && t.Namespace != null
                    && (t.Namespace.StartsWith("MementoMori.Ortega.Share.Data")
                        || t.Namespace.StartsWith("MementoMori.Ortega.Share.Enums")
                        || t.Namespace.StartsWith("MementoMori.Ortega.Share.Master.Data"))
                    && !t.IsSubclassOf(typeof(ApiRequestBase))
                    && !t.IsSubclassOf(typeof(ApiResponseBase)));

            foreach (var type in dataTypes)
            {
                // Exclude some types that are not needed
                if (type.Name.Contains("Attribute") || type.Name.Contains("Exception"))
                    continue;
                    
                AddClass(type);
            }

            // Generate all Ortega enums
            var enumTypes = ortegaAssembly.GetTypes()
                .Where(t => t.IsEnum
                    && t.Namespace != null
                    && (t.Namespace.StartsWith("MementoMori.Ortega.Share") || t.Namespace.StartsWith("MementoMori.Ortega.Common")));

            foreach (var type in enumTypes)
            {
                AddEnum(type);
            }

            Console.WriteLine($"[OrtegaGenerationSpec] Added {requestTypes.Count()} Request types");
            Console.WriteLine($"[OrtegaGenerationSpec] Added {responseTypes.Count()} Response types");
            Console.WriteLine($"[OrtegaGenerationSpec] Added {dataTypes.Count()} Data types");
            Console.WriteLine($"[OrtegaGenerationSpec] Added {enumTypes.Count()} Enum types");
        }

        public override void OnBeforeBarrelGeneration(OnBeforeBarrelGenerationArgs args)
        {
            AddBarrel(".", BarrelScope.Files);
        }

        /// <summary>
        /// Check whether the type is valid (excluding compiler-generated types and special types)
        /// </summary>
        private bool IsValidType(Type type)
        {
            // Exclude compiler-generated types (such as closure classes)
            if (type.Name.Contains("<>") || type.Name.Contains("__"))
                return false;

            // Exclude nested compiler-generated types
            if (type.IsNested && type.DeclaringType != null)
            {
                if (type.DeclaringType.Name.Contains("<>"))
                    return false;
            }

            // Exclude special types
            if (type.IsPointer || type.IsByRef || type.IsGenericTypeDefinition)
                return false;

            return true;
        }
    }
}
