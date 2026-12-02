using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VideoPlayer {
    /// <summary>
    /// Talks to Server\video_server.py over plain TCP (no TLS, so no 16 KB TLS block and no
    /// encryption work). The Portal sends "PLAY what" (a YouTube link, a video ID or search words);
    /// then each message is a 4-byte big-endian header followed by its bytes:
    ///   header 0                 the video ended
    ///   top bit clear, n > 0     a frame: n bytes of JPEG
    ///   top bit set, n = rest    a status line for the screen ("Downloading 40%"): n bytes of UTF-8
    /// The server sends at most two messages ahead: after that, one more for each byte the Portal
    /// sends back (SendReady), so frames never pile up and the picture stays in real time.
    /// </summary>
    public class FrameClient : IDisposable {
        public const int Ended = 0, TooBig = -1, Status = -2;

        readonly Socket socket;
        readonly byte[] header = new byte[4];
        readonly byte[] ready = { (byte)'+' };
        readonly byte[] text = new byte[512];

        /// <summary>The status line from the last ReadMessage that returned Status.</summary>
        public string StatusText = "";

        public FrameClient(string host, int port) {
            this.socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            this.socket.ReceiveTimeout = 30000;   // a slow YouTube download sends progress at least this often
            this.socket.SendTimeout = 10000;
            this.socket.Connect(new IPEndPoint(IPAddress.Parse(host), port));
        }

        public void Send(string line) {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            var sent = 0;
            while (sent < bytes.Length) sent += this.socket.Send(bytes, sent, bytes.Length - sent, SocketFlags.None);
        }

        /// <summary>Tells the server there is room for one more message.</summary>
        public void SendReady() => this.socket.Send(this.ready, 0, 1, SocketFlags.None);

        /// <summary>
        /// Reads the next message. A frame goes into buffer and its length is returned; otherwise
        /// Ended, Status (see StatusText) or TooBig (a frame bigger than buffer, read and thrown away).
        /// </summary>
        public int ReadMessage(byte[] buffer) {
            this.ReadExactly(this.header, 4);
            var isText = (this.header[0] & 0x80) != 0;
            var length = ((this.header[0] & 0x7F) << 24) | (this.header[1] << 16) | (this.header[2] << 8) | this.header[3];
            if (length == 0) return Ended;
            if (isText) {
                var keep = length < this.text.Length ? length : this.text.Length;
                this.ReadExactly(this.text, keep);
                this.Skip(length - keep, buffer);
                this.StatusText = new string(Encoding.UTF8.GetChars(this.text, 0, keep));
                return Status;
            }
            if (length > buffer.Length) {
                this.Skip(length, buffer);
                return TooBig;
            }
            this.ReadExactly(buffer, length);
            return length;
        }

        void Skip(int count, byte[] scratch) {
            while (count > 0) {
                var chunk = count < scratch.Length ? count : scratch.Length;
                this.ReadExactly(scratch, chunk);
                count -= chunk;
            }
        }

        void ReadExactly(byte[] buffer, int count) {
            var offset = 0;
            while (offset < count) {
                var read = this.socket.Receive(buffer, offset, count - offset, SocketFlags.None);
                if (read <= 0) throw new Exception("the PC closed the connection");
                offset += read;
            }
        }

        /// <summary>
        /// Sends one request line (FAVS, FAVADD ..., FAVDEL ...) and returns the server's whole text
        /// answer, read until it closes the connection.
        /// </summary>
        public static string Request(string host, int port, string line) {
            using (var client = new FrameClient(host, port)) {
                client.Send(line);
                var buffer = new byte[8192];
                var length = 0;
                while (length < buffer.Length) {
                    var read = client.socket.Receive(buffer, length, buffer.Length - length, SocketFlags.None);
                    if (read <= 0) break;
                    length += read;
                }
                return new string(Encoding.UTF8.GetChars(buffer, 0, length));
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
