using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public abstract class Behaviour : Component
    {
        public byte m_Enabled;

        protected Behaviour(ObjectReader reader) : base(reader)
        {
            if (reader.Fields.IsActive)
            {
                m_Enabled = (byte)reader.Fields.Integer("m_Enabled");
                return;
            }
            m_Enabled = reader.ReadByte();
            reader.AlignStream();
        }
    }
}
