using SkyEditor.IO.Binary;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SkyEditor.CtrToolkit.Infrastructure
{
    /// <summary>
    /// A <see cref="BinaryFile"/> that will delete the underlying file when disposed
    /// </summary>
    public class FileDeletingBinaryFile : BinaryFile
    {
        public FileDeletingBinaryFile(string filename) : base(filename)
        {
        }

        public override void Dispose()
        {
            base.Dispose();
            if (File.Exists(Filename))
            {
                File.Delete(Filename);             
            }
        }
    }
}
