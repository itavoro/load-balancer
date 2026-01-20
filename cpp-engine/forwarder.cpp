#include <iostream>
#include <vector>
#include <string>
#include <thread>
#include <atomic>
#include <cstring>
#include <unistd.h>
#include <sys/socket.h>
#include <netinet/in.h>
#include <arpa/inet.h>
#include <mutex>

class ConnectionPool {
private:
    std::vector<int> pool;
    std::mutex pool_mutex;
    size_t max_size;

public:
    ConnectionPool(size_t max) : max_size(max) {}

    int acquire(const std::string& host, int port) {
        std::lock_guard<std::mutex> lock(pool_mutex);
        
        if (!pool.empty()) {
            int fd = pool.back();
            pool.pop_back();
            return fd;
        }

        int sock = socket(AF_INET, SOCK_STREAM, 0);
        if (sock < 0) return -1;

        sockaddr_in addr{};
        addr.sin_family = AF_INET;
        addr.sin_port = htons(port);
        inet_pton(AF_INET, host.c_str(), &addr.sin_addr);

        if (connect(sock, (struct sockaddr*)&addr, sizeof(addr)) < 0) {
            close(sock);
            return -1;
        }

        return sock;
    }

    void release(int fd) {
        std::lock_guard<std::mutex> lock(pool_mutex);
        if (pool.size() < max_size) {
            pool.push_back(fd);
        } else {
            close(fd);
        }
    }
};

class FastForwarder {
private:
    ConnectionPool pool;
    std::atomic<uint64_t> bytes_forwarded{0};

public:
    FastForwarder() : pool(100) {}

    ssize_t forward_data(int src_fd, int dst_fd, char* buffer, size_t buf_size) {
        ssize_t bytes_read = recv(src_fd, buffer, buf_size, 0);
        if (bytes_read <= 0) return bytes_read;

        ssize_t bytes_sent = send(dst_fd, buffer, bytes_read, MSG_NOSIGNAL);
        if (bytes_sent > 0) {
            bytes_forwarded += bytes_sent;
        }
        return bytes_sent;
    }

    void proxy_connection(int client_fd, const std::string& backend_host, int backend_port) {
        int backend_fd = pool.acquire(backend_host, backend_port);
        if (backend_fd < 0) {
            close(client_fd);
            return;
        }

        const size_t BUFFER_SIZE = 16384;
        char* buffer1 = new char[BUFFER_SIZE];
        char* buffer2 = new char[BUFFER_SIZE];

        fd_set read_fds;
        int max_fd = std::max(client_fd, backend_fd) + 1;

        while (true) {
            FD_ZERO(&read_fds);
            FD_SET(client_fd, &read_fds);
            FD_SET(backend_fd, &read_fds);

            timeval timeout{1, 0};
            int activity = select(max_fd, &read_fds, nullptr, nullptr, &timeout);

            if (activity < 0) break;
            if (activity == 0) continue;

            if (FD_ISSET(client_fd, &read_fds)) {
                if (forward_data(client_fd, backend_fd, buffer1, BUFFER_SIZE) <= 0) break;
            }

            if (FD_ISSET(backend_fd, &read_fds)) {
                if (forward_data(backend_fd, client_fd, buffer2, BUFFER_SIZE) <= 0) break;
            }
        }

        delete[] buffer1;
        delete[] buffer2;
        close(client_fd);
        pool.release(backend_fd);
    }

    uint64_t get_bytes_forwarded() const {
        return bytes_forwarded.load();
    }
};

extern "C" {
    FastForwarder* forwarder_create() {
        return new FastForwarder();
    }

    void forwarder_proxy(FastForwarder* fw, int client_fd, const char* host, int port) {
        fw->proxy_connection(client_fd, std::string(host), port);
    }

    uint64_t forwarder_get_stats(FastForwarder* fw) {
        return fw->get_bytes_forwarded();
    }

    void forwarder_destroy(FastForwarder* fw) {
        delete fw;
    }
}

int main() {
    FastForwarder forwarder;
    
    int server_fd = socket(AF_INET, SOCK_STREAM, 0);
    int opt = 1;
    setsockopt(server_fd, SOL_SOCKET, SO_REUSEADDR, &opt, sizeof(opt));

    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_addr.s_addr = INADDR_ANY;
    address.sin_port = htons(9090);

    bind(server_fd, (struct sockaddr*)&address, sizeof(address));
    listen(server_fd, 128);

    std::cout << "C++ Forwarder listening on port 9090\n";

    while (true) {
        sockaddr_in client_addr{};
        socklen_t client_len = sizeof(client_addr);
        int client_fd = accept(server_fd, (struct sockaddr*)&client_addr, &client_len);
        
        if (client_fd >= 0) {
            std::thread([&forwarder, client_fd]() {
                forwarder.proxy_connection(client_fd, "127.0.0.1", 8080);
            }).detach();
        }
    }

    close(server_fd);
    return 0;
}
