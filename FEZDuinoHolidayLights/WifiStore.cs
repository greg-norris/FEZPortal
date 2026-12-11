using System;
using System.Diagnostics;
using System.Text;
using GHIElectronics.TinyCLR.Devices.SecureStorage;

namespace HolidayLights.Duino {
    /// <summary>
    /// The home network the Portal handed over, kept in the chip's configuration flash (SecureStorage's
    /// Configuration region: 128 KB on the FEZ Duino's SC20100, kept through power-ups and redeploys,
    /// wiped by an Erase All). This app is its only user.
    ///
    /// Flash can only be written once between erases, so every save adds a new 128-byte record after
    /// the last one and the newest valid record wins. The whole region is erased only when it is full
    /// (after about 1000 saves). A record:
    ///   0-3 "HLW1", 4 name length, 5 password length, 6-7 checksum of bytes 4-5 and 8-127,
    ///   8-39 name (UTF-8), 40-103 password (UTF-8), the rest 0.
    /// A record cut short by a power cut fails its checksum and is skipped.
    /// </summary>
    public class WifiStore {
        const int RecordBytes = 128;
        const int NameAt = 8, PasswordAt = 40;
        static readonly byte[] Magic = { (byte)'H', (byte)'L', (byte)'W', (byte)'1' };

        readonly SecureStorageController storage;
        readonly uint blockSize, blocksPerRecord, records;
        readonly byte[] block;
        uint next;      // the first blank record

        public WifiStore() {
            this.storage = new SecureStorageController(SecureStorage.Configuration);
            this.blockSize = this.storage.BlockSize;
            this.blocksPerRecord = (RecordBytes + this.blockSize - 1) / this.blockSize;
            this.records = this.storage.TotalSize / (this.blocksPerRecord * this.blockSize);
            this.block = new byte[this.blockSize];
        }

        /// <summary>The newest saved network; false when there is none.</summary>
        public bool Load(out string ssid, out string password) {
            ssid = password = null;
            var record = new byte[this.blocksPerRecord * this.blockSize];
            uint r = 0;
            for (; r < this.records; r++) {
                var first = r * this.blocksPerRecord;
                if (this.storage.IsBlank(first)) break;
                for (uint b = 0; b < this.blocksPerRecord; b++) {
                    this.storage.Read(first + b, this.block);
                    Array.Copy(this.block, 0, record, (int)(b * this.blockSize), (int)this.blockSize);
                }
                string name, secret;
                if (Parse(record, out name, out secret)) {
                    ssid = name;
                    password = secret;
                }
            }
            this.next = r;
            Debug.WriteLine("Wi-Fi store: " + r + " record(s) of " + this.records + (ssid != null ? ", home network " + ssid : ", no home network"));
            return ssid != null;
        }

        /// <summary>Saves a network as the newest record (call Load first, once, to find the end).</summary>
        public void Save(string ssid, string password) {
            var record = Build(ssid, password, (int)(this.blocksPerRecord * this.blockSize));
            if (this.next >= this.records) {
                Debug.WriteLine("Wi-Fi store: full, erasing");
                this.storage.Erase();
                this.next = 0;
            }
            var first = this.next * this.blocksPerRecord;
            for (uint b = 0; b < this.blocksPerRecord; b++) {
                Array.Copy(record, (int)(b * this.blockSize), this.block, 0, (int)this.blockSize);
                this.storage.Write(first + b, this.block);
            }
            this.next++;
        }

        static byte[] Build(string ssid, string password, int size) {
            var name = Encoding.UTF8.GetBytes(ssid);
            var secret = Encoding.UTF8.GetBytes(password ?? "");
            var record = new byte[size];
            Array.Copy(Magic, record, Magic.Length);
            record[4] = (byte)name.Length;
            record[5] = (byte)secret.Length;
            Array.Copy(name, 0, record, NameAt, name.Length);
            Array.Copy(secret, 0, record, PasswordAt, secret.Length);
            var sum = Checksum(record);
            record[6] = (byte)(sum >> 8);
            record[7] = (byte)sum;
            return record;
        }

        static bool Parse(byte[] record, out string ssid, out string password) {
            ssid = password = null;
            for (var i = 0; i < Magic.Length; i++) {
                if (record[i] != Magic[i]) return false;
            }
            int nameLength = record[4], secretLength = record[5];
            if (nameLength == 0 || nameLength > PasswordAt - NameAt || secretLength > 64) return false;
            if ((record[6] << 8 | record[7]) != Checksum(record)) return false;
            ssid = Encoding.UTF8.GetString(record, NameAt, nameLength);
            password = Encoding.UTF8.GetString(record, PasswordAt, secretLength);
            return true;
        }

        /// <summary>A simple position-weighted sum of the lengths and bytes 8-127, enough to spot a half-written record.</summary>
        static int Checksum(byte[] record) {
            var sum = record[4] * 256 + record[5];
            for (var i = NameAt; i < RecordBytes; i++) sum = (sum * 31 + record[i] + 1) & 0xFFFF;
            return sum;
        }
    }
}
