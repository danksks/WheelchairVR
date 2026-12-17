using System.Net;
using System.Net.Sockets;
using Futurift.Options;

namespace Futurift.DataSenders
{
    public class UdpPortSender : IDataSender
    {
        private readonly object _socketLock = new object();
        private readonly IPEndPoint _endPoint;
        private UdpClient _udpClient;

        public UdpPortSender(UdpOptions options)
        {
            _endPoint = new IPEndPoint(IPAddress.Parse(options.ip), options.port);
        }

        public bool IsConnected
        {
            get
            {
                lock (_socketLock)
                    return _udpClient != null;
            }
        }

        public void Start()
        {
            lock (_socketLock)
            {
                if (_udpClient != null)
                    return;

                var client = new UdpClient(_endPoint.AddressFamily);
                try
                {
                    client.Client.Blocking = false;
                    _udpClient = client;
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            }
        }

        public void SendData(byte[] data)
        {
            lock (_socketLock)
            {
                if (_udpClient == null)
                    return;

                if (_udpClient.Send(data, data.Length, _endPoint) != data.Length)
                    throw new SocketException((int)SocketError.MessageSize);
            }
        }

        public void Stop()
        {
            lock (_socketLock)
            {
                _udpClient?.Dispose();
                _udpClient = null;
            }
        }
    }
}
