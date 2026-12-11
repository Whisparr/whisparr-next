using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.Messaging.Commands
{
    public class CommandEqualityComparer : IEqualityComparer<Command>
    {
        public static readonly CommandEqualityComparer Instance = new CommandEqualityComparer();

        private CommandEqualityComparer()
        {
        }

        public bool Equals(Command x, Command y)
        {
            if (x.GetType() != y.GetType())
            {
                return false;
            }

            // Same type, so both share one set of properties
            foreach (var property in x.GetType().GetProperties())
            {
                if (property.Name == "Id" || property.DeclaringType == typeof(Command))
                {
                    continue;
                }

                if (!ValuesEqual(property.GetValue(x, null), property.GetValue(y, null), property.PropertyType))
                {
                    return false;
                }
            }

            return true;
        }

        // Null in both is equal, and the properties after it still decide
        private static bool ValuesEqual(object xValue, object yValue, Type type)
        {
            if (xValue == null || yValue == null)
            {
                return xValue == null && yValue == null;
            }

            if (!typeof(IEnumerable).IsAssignableFrom(type))
            {
                return xValue.Equals(yValue);
            }

            var xValueCollection = ((IEnumerable)xValue).Cast<object>();
            var yValueCollection = ((IEnumerable)yValue).Cast<object>();

            return !xValueCollection.Except(yValueCollection).Any() && !yValueCollection.Except(xValueCollection).Any();
        }

        public int GetHashCode(Command obj)
        {
            return obj.GetHashCode();
        }
    }
}
