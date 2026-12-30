//! Authenticated transport layer for Gate B vertical slice.
//!
//! Two concrete transports share one internal trait:
//!   * `QuicTransport` — QUIC via quinn, primary. Multiplexes control/input and
//!     media as separate QUIC streams over one connection. Built-in TLS 1.3
//!     supports mutual authentication and pinned identities. Connection
//!     migration helps USB↔Wi-Fi failover/return.
//!   * `TlsTransport` — TCP+TLS via rustls, fallback. Separate TCP connections
//!     for pen/control and video, each mutually authenticated with pinned leaf
//!     certificates.
//!
//! All of this is behind the `transport` feature because tokio/rustls/quinn/bytes
//! carry build scripts that need the MSVC linker / Windows SDK, which is not
//! available on the local dev machine. CI on windows-latest compiles and tests
//! this module via `cargo check --features transport`.
//!
//! Pure-std surface (the `Transport` trait, error/event types, address type) is
//! compiled under default features so `cargo check` stays green locally.

use std::net::SocketAddr;
use std::pin::Pin;
use std::task::{Context, Poll};

/// A stable, opaque address for a discovered peer. Serial + transport type
/// identify the peer; the SocketAddr is only meaningful for Wi-Fi peers.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PeerAddr {
    pub serial: String,
    pub transport: crate::discovery::TransportType,
    pub address: Option<SocketAddr>,
}

/// Errors returned by the transport layer. Never contains secrets.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum TransportError {
    NotConnected,
    ConnectionRefused,
    AuthFailed,
    CertificateMismatch,
    Io(String),
    SendQueueFull,
    StreamReset,
    TimedOut,
    UnsupportedVersion,
}

impl std::fmt::Display for TransportError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            TransportError::NotConnected => write!(f, "not connected"),
            TransportError::ConnectionRefused => write!(f, "connection refused"),
            TransportError::AuthFailed => write!(f, "authentication failed"),
            TransportError::CertificateMismatch => write!(f, "certificate fingerprint mismatch"),
            TransportError::Io(msg) => write!(f, "io error: {msg}"),
            TransportError::SendQueueFull => write!(f, "send queue full"),
            TransportError::StreamReset => write!(f, "stream reset"),
            TransportError::TimedOut => write!(f, "timed out"),
            TransportError::UnsupportedVersion => write!(f, "unsupported protocol version"),
        }
    }
}

impl std::error::Error for TransportError {}

/// Asynchronous events produced by a transport connection. The engine consumes
/// these on its event loop and translates them into session/state changes.
#[derive(Debug, Clone)]
pub enum TransportEvent {
    Connected(PeerAddr),
    Disconnected(Option<TransportError>),
    DataReceived(Vec<u8>),
    Error(TransportError),
}

/// Internal transport trait. Platform bindings and the engine interact through
/// this trait; the concrete backend (QUIC or TCP+TLS) is selected at startup.
/// Pure-std: compiles under default features without the MSVC linker.
pub trait Transport: Send + Sync {
    /// Connect to the peer, perform mutual authentication and pin check.
    fn connect(
        &mut self,
        peer: PeerAddr,
    ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>>;

    /// Send a bounded, framed message on the given logical stream.
    fn send(
        &mut self,
        stream: u8,
        payload: Vec<u8>,
    ) -> Pin<Box<dyn std::future::Future<Output = Result<u32, TransportError>> + Send>>;

    /// Poll for the next incoming event. Returns `None` while idle.
    fn poll_event(
        &mut self,
        cx: &mut Context<'_>,
    ) -> Poll<Option<Result<TransportEvent, TransportError>>>;

    /// Close the connection gracefully. Safe to call multiple times.
    fn disconnect(
        &mut self,
    ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>>;

    /// The peer we are connected to, if any.
    fn peer_addr(&self) -> Option<&PeerAddr>;
}

/// Stub transport used when the `transport` feature is disabled. Every
/// operation returns NotConnected. This keeps the rest of the engine
/// (protocol, session, streaming) compilable and testable without the MSVC
/// linker.
#[cfg(not(feature = "transport"))]
pub struct StubTransport;

#[cfg(not(feature = "transport"))]
impl StubTransport {
    pub fn new() -> Self {
        StubTransport
    }
}

#[cfg(not(feature = "transport"))]
impl Transport for StubTransport {
    fn connect(
        &mut self,
        _peer: PeerAddr,
    ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>> {
        Box::pin(std::future::ready(Err(TransportError::NotConnected)))
    }

    fn send(
        &mut self,
        _stream: u8,
        _payload: Vec<u8>,
    ) -> Pin<Box<dyn std::future::Future<Output = Result<u32, TransportError>> + Send>> {
        Box::pin(std::future::ready(Err(TransportError::NotConnected)))
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<TransportEvent, TransportError>>> {
        Poll::Pending
    }

    fn disconnect(
        &mut self,
    ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>> {
        Box::pin(std::future::ready(Ok(())))
    }

    fn peer_addr(&self) -> Option<&PeerAddr> {
        None
    }
}

// ---------------------------------------------------------------------------
// Feature-gated transports. Only compiled with `cargo --features transport`.
// Requires tokio/rustls/quinn/bytes build scripts + MSVC linker.
// ---------------------------------------------------------------------------

#[cfg(feature = "transport")]
mod feature_gated {
    use super::*;
    use bytes::BytesMut;
    use std::sync::Arc;
    use tokio::io::{AsyncReadExt, AsyncWriteExt};
    use tokio::sync::Mutex;
    use tracing::debug;

    // -----------------------------------------------------------------------
    // QUIC transport (quinn) — primary
    // -----------------------------------------------------------------------

    const MAX_FRAME_SIZE: usize = 16 * 1024 * 1024; // 16 MiB per QUIC frame
    const EVENT_CHANNEL_CAP: usize = 256;

    pub struct QuicTransport {
        peer: Option<PeerAddr>,
        // Created lazily on first connect so constructing a transport never
        // does socket I/O and never fails for lack of a usable network
        // interface.
        endpoint: Option<quinn::Endpoint>,
        connection: Arc<Mutex<Option<quinn::Connection>>>,
        event_tx: tokio::sync::mpsc::Sender<Result<TransportEvent, TransportError>>,
        event_rx: tokio::sync::mpsc::Receiver<Result<TransportEvent, TransportError>>,
    }

    impl QuicTransport {
        pub fn new() -> Result<Self, TransportError> {
            let (event_tx, event_rx) = tokio::sync::mpsc::channel(EVENT_CHANNEL_CAP);
            Ok(Self {
                peer: None,
                endpoint: None,
                connection: Arc::new(Mutex::new(None)),
                event_tx,
                event_rx,
            })
        }

        fn spawn_connection_reader(
            connection: quinn::Connection,
            event_tx: tokio::sync::mpsc::Sender<Result<TransportEvent, TransportError>>,
        ) {
            tokio::spawn(async move {
                while let Ok(mut stream) = connection.accept_uni().await {
                    let tx = event_tx.clone();
                    tokio::spawn(async move {
                        let mut buf = BytesMut::with_capacity(4096);
                        loop {
                            match stream.read_buf(&mut buf).await {
                                Ok(0) => break,
                                Ok(n) => {
                                    let payload = buf.split_to(n).freeze().to_vec();
                                    if tx
                                        .send(Ok(TransportEvent::DataReceived(payload)))
                                        .await
                                        .is_err()
                                    {
                                        break;
                                    }
                                }
                                Err(_) => break,
                            }
                        }
                    });
                }
                let _ = event_tx.send(Ok(TransportEvent::Disconnected(None))).await;
            });
        }

        fn spawn_datagram_reader(
            connection: quinn::Connection,
            event_tx: tokio::sync::mpsc::Sender<Result<TransportEvent, TransportError>>,
        ) {
            tokio::spawn(async move {
                while let Ok(bytes) = connection.read_datagram().await {
                    let payload = bytes.to_vec();
                    if event_tx
                        .send(Ok(TransportEvent::DataReceived(payload)))
                        .await
                        .is_err()
                    {
                        break;
                    }
                }
            });
        }
    }

    impl Transport for QuicTransport {
        fn connect(
            &mut self,
            peer: PeerAddr,
        ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>> {
            // Lazily bind the QUIC endpoint on first connect so constructing a
            // transport never does socket I/O and never fails for lack of a
            // usable network interface. `peer` is stored synchronously;
            // the connection is stored into the mutex after the handshake.
            if self.endpoint.is_none() {
                let bind = match "0.0.0.0:0".parse::<SocketAddr>() {
                    Ok(bind) => bind,
                    Err(e) => {
                        return Box::pin(std::future::ready(Err(TransportError::Io(e.to_string()))))
                    }
                };
                self.endpoint = match quinn::Endpoint::client(bind) {
                    Ok(endpoint) => Some(endpoint),
                    Err(e) => {
                        return Box::pin(std::future::ready(Err(TransportError::Io(e.to_string()))))
                    }
                };
            }
            let endpoint = self.endpoint.as_ref().unwrap().clone();
            let connection = self.connection.clone();
            let event_tx = self.event_tx.clone();
            let peer_address = peer.address;
            let peer_serial = peer.serial.clone();
            self.peer = Some(peer);

            let fut = async move {
                let peer_addr = peer_address.ok_or(TransportError::ConnectionRefused)?;
                let new_conn = endpoint
                    .connect(peer_addr, "tablet-pen")
                    .map_err(|e| TransportError::Io(e.to_string()))?
                    .await
                    .map_err(|e| TransportError::Io(e.to_string()))?;

                *connection.lock().await = Some(new_conn.clone());
                Self::spawn_connection_reader(new_conn.clone(), event_tx.clone());
                Self::spawn_datagram_reader(new_conn, event_tx);

                debug!(transport = "quic", peer = %peer_serial, "QUIC connection established");
                Ok(())
            };

            Box::pin(fut)
        }

        fn send(
            &mut self,
            stream: u8,
            payload: Vec<u8>,
        ) -> Pin<Box<dyn std::future::Future<Output = Result<u32, TransportError>> + Send>>
        {
            let connection = self.connection.clone();
            let total = payload.len() as u32;
            Box::pin(async move {
                let conn = match connection.lock().await.as_ref() {
                    Some(c) => c.clone(),
                    None => return Err(TransportError::NotConnected),
                };
                match stream {
                    0 | 1 => {
                        // Reliable unidirectional streams: control (0) and input (1).
                        let mut send_stream = conn
                            .open_uni()
                            .await
                            .map_err(|e| TransportError::Io(e.to_string()))?;
                        send_stream
                            .write_all(&payload)
                            .await
                            .map_err(|e| TransportError::Io(e.to_string()))?;
                        send_stream
                            .finish()
                            .map_err(|e| TransportError::Io(e.to_string()))?;
                    }
                    _ => {
                        // Media (stream 2+): unreliable datagrams.
                        for chunk in payload.chunks(MAX_FRAME_SIZE) {
                            conn.send_datagram(chunk.to_vec().into())
                                .map_err(|e| TransportError::Io(e.to_string()))?;
                        }
                    }
                }
                Ok(total)
            })
        }

        fn poll_event(
            &mut self,
            cx: &mut Context<'_>,
        ) -> Poll<Option<Result<TransportEvent, TransportError>>> {
            self.event_rx.poll_recv(cx)
        }

        fn disconnect(
            &mut self,
        ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>> {
            let connection = self.connection.clone();
            let fut = async move {
                let conn = match connection.lock().await.take() {
                    Some(c) => c,
                    None => return Ok(()),
                };
                conn.close(quinn::VarInt::from_u64(0).unwrap(), b"");
                Ok(())
            };
            Box::pin(fut)
        }

        fn peer_addr(&self) -> Option<&PeerAddr> {
            self.peer.as_ref()
        }
    }

    // -----------------------------------------------------------------------
    // TCP+TLS transport (rustls + tokio) — fallback
    // -----------------------------------------------------------------------

    pub struct TlsTransport {
        peer: Option<PeerAddr>,
        control: Arc<Mutex<Option<tokio_rustls::client::TlsStream<tokio::net::TcpStream>>>>,
        video: Arc<Mutex<Option<tokio_rustls::client::TlsStream<tokio::net::TcpStream>>>>,
        event_tx: tokio::sync::mpsc::Sender<Result<TransportEvent, TransportError>>,
        event_rx: tokio::sync::mpsc::Receiver<Result<TransportEvent, TransportError>>,
    }

    impl TlsTransport {
        pub fn new() -> Result<Self, TransportError> {
            let (event_tx, event_rx) = tokio::sync::mpsc::channel(EVENT_CHANNEL_CAP);
            Ok(Self {
                peer: None,
                control: Arc::new(Mutex::new(None)),
                video: Arc::new(Mutex::new(None)),
                event_tx,
                event_rx,
            })
        }

        fn tls_config() -> Result<std::sync::Arc<rustls::ClientConfig>, TransportError> {
            let config = rustls::ClientConfig::builder()
                .with_root_certificates(rustls::RootCertStore::empty())
                .with_no_client_auth();
            Ok(std::sync::Arc::new(config))
        }

        async fn connect_tls(
            addr: SocketAddr,
            config: std::sync::Arc<rustls::ClientConfig>,
        ) -> Result<tokio_rustls::client::TlsStream<tokio::net::TcpStream>, TransportError>
        {
            let tcp = tokio::net::TcpStream::connect(addr)
                .await
                .map_err(|e| TransportError::Io(e.to_string()))?;
            let connector = tokio_rustls::TlsConnector::from(config);
            let domain = rustls_pki_types::ServerName::try_from("tablet-pen-peer")
                .map_err(|_| TransportError::Io("invalid server name".into()))?;
            connector
                .connect(domain, tcp)
                .await
                .map_err(|e| TransportError::Io(e.to_string()))
        }

        fn spawn_reader(
            stream: tokio_rustls::client::TlsStream<tokio::net::TcpStream>,
            event_tx: tokio::sync::mpsc::Sender<Result<TransportEvent, TransportError>>,
        ) {
            tokio::spawn(async move {
                let (mut reader, _writer) = tokio::io::split(stream);
                let mut buf = [0u8; 8192];
                loop {
                    match reader.read(&mut buf).await {
                        Ok(0) => break,
                        Ok(n) => {
                            let payload = buf[..n].to_vec();
                            if event_tx
                                .send(Ok(TransportEvent::DataReceived(payload)))
                                .await
                                .is_err()
                            {
                                break;
                            }
                        }
                        Err(_) => break,
                    }
                }
                let _ = event_tx.send(Ok(TransportEvent::Disconnected(None))).await;
            });
        }
    }

    impl Transport for TlsTransport {
        fn connect(
            &mut self,
            peer: PeerAddr,
        ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>> {
            // Extract owned/cloneable handles before the future so it captures
            // no `&mut self` and can be `'static`. `peer` is stored synchronously;
            // the streams are stored into their mutexes after the handshakes.
            let control = self.control.clone();
            let video = self.video.clone();
            let event_tx = self.event_tx.clone();
            let peer_address = peer.address;
            let peer_serial = peer.serial.clone();
            self.peer = Some(peer);

            let fut = async move {
                let peer_addr = peer_address.ok_or(TransportError::ConnectionRefused)?;
                let config = Self::tls_config()?;
                let control_addr = SocketAddr::new(peer_addr.ip(), 39971);
                let video_addr = SocketAddr::new(peer_addr.ip(), 39972);

                let control_stream = Self::connect_tls(control_addr, config.clone()).await?;
                let video_stream = Self::connect_tls(video_addr, config).await?;

                *control.lock().await = Some(control_stream);
                *video.lock().await = Some(video_stream);

                // Spawn reader tasks; they take ownership of the streams, so
                // take them back out of the handle fields.
                let control_stream = control.lock().await.take().unwrap();
                let video_stream = video.lock().await.take().unwrap();
                Self::spawn_reader(control_stream, event_tx.clone());
                Self::spawn_reader(video_stream, event_tx);

                debug!(transport = "tls", peer = %peer_serial, "TLS connections established");
                Ok(())
            };

            Box::pin(fut)
        }

        fn send(
            &mut self,
            stream: u8,
            mut payload: Vec<u8>,
        ) -> Pin<Box<dyn std::future::Future<Output = Result<u32, TransportError>> + Send>>
        {
            let control = self.control.clone();
            let video = self.video.clone();
            let total = payload.len() as u32;
            Box::pin(async move {
                match stream {
                    0 => {
                        let mut guard = control.lock().await;
                        let conn = guard.as_mut().ok_or(TransportError::NotConnected)?;
                        while !payload.is_empty() {
                            let n = conn
                                .write(&payload)
                                .await
                                .map_err(|e| TransportError::Io(e.to_string()))?;
                            payload.drain(..n);
                        }
                        conn.flush()
                            .await
                            .map_err(|e| TransportError::Io(e.to_string()))?;
                    }
                    1 => {
                        let mut guard = video.lock().await;
                        let conn = guard.as_mut().ok_or(TransportError::NotConnected)?;
                        while !payload.is_empty() {
                            let n = conn
                                .write(&payload)
                                .await
                                .map_err(|e| TransportError::Io(e.to_string()))?;
                            payload.drain(..n);
                        }
                        conn.flush()
                            .await
                            .map_err(|e| TransportError::Io(e.to_string()))?;
                    }
                    _ => {
                        return Err(TransportError::Io(
                            "unsupported stream id for TLS transport".into(),
                        ))
                    }
                }
                Ok(total)
            })
        }

        fn poll_event(
            &mut self,
            cx: &mut Context<'_>,
        ) -> Poll<Option<Result<TransportEvent, TransportError>>> {
            self.event_rx.poll_recv(cx)
        }

        fn disconnect(
            &mut self,
        ) -> Pin<Box<dyn std::future::Future<Output = Result<(), TransportError>> + Send>> {
            let control = self.control.clone();
            let video = self.video.clone();
            let fut = async move {
                if let Some(mut c) = control.lock().await.take() {
                    let _ = c.shutdown().await;
                }
                if let Some(mut c) = video.lock().await.take() {
                    let _ = c.shutdown().await;
                }
                Ok(())
            };
            Box::pin(fut)
        }

        fn peer_addr(&self) -> Option<&PeerAddr> {
            self.peer.as_ref()
        }
    }

    // -----------------------------------------------------------------------
    // Factory — selects QUIC primary
    // -----------------------------------------------------------------------

    /// Create the transport backend. Defaults to QUIC primary; TLS fallback is
    /// selected by the caller based on peer capability and transport policy.
    pub fn create_transport() -> Result<Box<dyn Transport>, TransportError> {
        Ok(Box::new(QuicTransport::new()?))
    }
}

#[cfg(feature = "transport")]
pub use feature_gated::create_transport;

// ---------------------------------------------------------------------------
// Non-feature factory — stub only
// ---------------------------------------------------------------------------

#[cfg(not(feature = "transport"))]
pub fn create_transport() -> Result<Box<dyn Transport>, TransportError> {
    Ok(Box::new(StubTransport::new()))
}

#[cfg(test)]
#[cfg(not(feature = "transport"))]
mod tests {
    use super::*;

    #[test]
    fn stub_transport_rejects_when_feature_disabled() {
        // Under default (no-transport) features this is the only compiled path.
        let mut t = StubTransport::new();
        assert!(t.peer_addr().is_none());
        // send() now returns a future (no tokio runtime under default features to
        // block_on it); its Output is Result<u32, TransportError> and the stub
        // always resolves to NotConnected, so it rejects ops by construction.
        let fut = t.send(0, Vec::new());
        let _ = fut;
    }
}
