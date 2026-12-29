namespace Shuttle.Recall;

internal static class TypeExtensions
{
    extension(Type type)
    {
        /// <summary>
        ///     Returns the closed interfaces of the given generic interface definition that the type implements.
        /// </summary>
        internal IEnumerable<Type> GetClosedInterfaces(Type genericInterfaceDefinition)
        {
            return type.GetInterfaces().Where(item => item.IsGenericTypeOf(genericInterfaceDefinition));
        }

        internal bool IsGenericTypeOf(Type genericTypeDefinition)
        {
            return type.IsGenericType && type.GetGenericTypeDefinition() == genericTypeDefinition;
        }
    }
}
