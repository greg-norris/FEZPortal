using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VideoBench {
    /// <summary>
    /// Talks to Server\bench_server.py over plain TCP (no TLS, so no 16 KB TLS block and no
    /// encryption work). Each request is one text line; every frame comes back as a 4-byte
    /// big-endian length followed by that many bytes of JPEG. A length of 0 ends a stream.
    ///   IMAGE w h quality             -> one frame
    ///   STREAM w h quality seconds    -> frames as fast as the Portal takes them, then 0
    /// </summary>
    public class FrameClient : IDisposable {
        readonly Socket socket;
        readonly byte[] header = new byte[4];

        /// <summary>Bytes received since the client was made (headers included).</summary>
        public long BytesReceived;

        public FrameClient(string host, int port) {
            this.socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            this.socket.ReceiveTimeout = 10000;
            this.socket.SendTimeout = 10000;
            this.socket.Connect(new IPEndPoint(IPAddress.Parse(host), port));
        }

        public void Send(string line) {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            var sent = 0;
            while (sent < bytes.Length) sent += this.socket.Send(bytes, sent, bytes.Length - sent, SocketFlags.None);
        }

        /// <summary>
        /// Reads the next frame into buffer. Returns its length, 0 at the end of a stream, or -1 if
        /// the frame was bigger than the buffer (it is read and thrown away).
        /// </summary>
        public int ReadFrame(byte[] buffer) {
            this.ReadExactly(this.header, 4);
            var length = (this.header[0] << 24) | (this.header[1] << 16) | (this.header[2] << 8) | this.header[3];
            if (length <= 0) return 0;
            if (length > buffer.Length) {
                while (length > 0) {
                    var chunk = length < buffer.Length ? length : buffer.Length;
                    this.ReadExactly(buffer, chunk);
                    length -= chunk;
                }
                return -1;
            }
            this.ReadExactly(buffer, length);
            return length;
        }

        void ReadExactly(byte[] buffer, int count) {
            var offset = 0;
            while (offset < count) {
                var read = this.socket.Receive(buffer, offset, count - offset, SocketFlags.None);
                if (read <= 0) throw new Exception("Server closed the connection");
                offset += read;
                this.BytesReceived += read;
            }
        }

        public void Dispose() {
            try {
                this.socket.Close();
            }
            catch { }
        }
    }
}
