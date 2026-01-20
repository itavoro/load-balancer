use std::sync::Arc;
use tokio::sync::RwLock;
use tokio::net::{TcpListener, TcpStream};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use std::time::Duration;
use serde::{Deserialize, Serialize};

#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct Backend {
    pub host: String,
    pub port: u16,
    pub healthy: bool,
    pub connections: usize,
}

pub struct LoadBalancer {
    backends: Arc<RwLock<Vec<Backend>>>,
    current_index: Arc<RwLock<usize>>,
}

impl LoadBalancer {
    pub fn new(backends: Vec<Backend>) -> Self {
        LoadBalancer {
            backends: Arc::new(RwLock::new(backends)),
            current_index: Arc::new(RwLock::new(0)),
        }
    }

    pub async fn get_next_backend(&self) -> Option<Backend> {
        let backends = self.backends.read().await;
        let healthy_backends: Vec<&Backend> = backends.iter().filter(|b| b.healthy).collect();
        
        if healthy_backends.is_empty() {
            return None;
        }

        let mut index = self.current_index.write().await;
        *index = (*index + 1) % healthy_backends.len();
        Some(healthy_backends[*index].clone())
    }

    pub async fn handle_connection(&self, mut client: TcpStream) -> std::io::Result<()> {
        let backend = match self.get_next_backend().await {
            Some(b) => b,
            None => return Err(std::io::Error::new(std::io::ErrorKind::Other, "No healthy backends")),
        };

        let backend_addr = format!("{}:{}", backend.host, backend.port);
        let mut backend_stream = TcpStream::connect(&backend_addr).await?;

        let (mut client_read, mut client_write) = client.split();
        let (mut backend_read, mut backend_write) = backend_stream.split();

        let client_to_backend = tokio::spawn(async move {
            let mut buf = vec![0u8; 8192];
            loop {
                match client_read.read(&mut buf).await {
                    Ok(0) => break,
                    Ok(n) => {
                        if backend_write.write_all(&buf[..n]).await.is_err() {
                            break;
                        }
                    }
                    Err(_) => break,
                }
            }
        });

        let backend_to_client = tokio::spawn(async move {
            let mut buf = vec![0u8; 8192];
            loop {
                match backend_read.read(&mut buf).await {
                    Ok(0) => break,
                    Ok(n) => {
                        if client_write.write_all(&buf[..n]).await.is_err() {
                            break;
                        }
                    }
                    Err(_) => break,
                }
            }
        });

        let _ = tokio::join!(client_to_backend, backend_to_client);
        Ok(())
    }

    pub async fn start_health_checks(&self) {
        let backends = self.backends.clone();
        tokio::spawn(async move {
            loop {
                {
                    let mut backends_write = backends.write().await;
                    for backend in backends_write.iter_mut() {
                        let addr = format!("{}:{}", backend.host, backend.port);
                        backend.healthy = TcpStream::connect(&addr).await.is_ok();
                    }
                }
                tokio::time::sleep(Duration::from_secs(5)).await;
            }
        });
    }

    pub async fn run(&self, listen_addr: &str) -> std::io::Result<()> {
        let listener = TcpListener::bind(listen_addr).await?;
        
        loop {
            let (socket, _) = listener.accept().await?;
            let lb = self.clone();
            tokio::spawn(async move {
                let _ = lb.handle_connection(socket).await;
            });
        }
    }
}

impl Clone for LoadBalancer {
    fn clone(&self) -> Self {
        LoadBalancer {
            backends: self.backends.clone(),
            current_index: self.current_index.clone(),
        }
    }
}

#[no_mangle]
pub extern "C" fn create_load_balancer() -> *mut LoadBalancer {
    let backends = vec![
        Backend { host: "127.0.0.1".to_string(), port: 8081, healthy: true, connections: 0 },
        Backend { host: "127.0.0.1".to_string(), port: 8082, healthy: true, connections: 0 },
    ];
    Box::into_raw(Box::new(LoadBalancer::new(backends)))
}
