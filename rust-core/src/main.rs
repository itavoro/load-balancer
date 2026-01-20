use rust_core::{Backend, LoadBalancer};

#[tokio::main]
async fn main() {
    let backends = vec![
        Backend { host: "127.0.0.1".to_string(), port: 8081, healthy: true, connections: 0 },
        Backend { host: "127.0.0.1".to_string(), port: 8082, healthy: true, connections: 0 },
        Backend { host: "127.0.0.1".to_string(), port: 8083, healthy: true, connections: 0 },
    ];

    let lb = LoadBalancer::new(backends);
    lb.start_health_checks().await;

    println!("Load balancer listening on 0.0.0.0:8080");
    lb.run("0.0.0.0:8080").await.unwrap();
}
