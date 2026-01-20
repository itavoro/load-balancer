CXX = g++
CXXFLAGS = -std=c++17 -O3 -pthread -Wall
TARGET = forwarder
SOURCES = forwarder.cpp

all: $(TARGET)

$(TARGET): $(SOURCES)
	$(CXX) $(CXXFLAGS) -o $(TARGET) $(SOURCES)

clean:
	rm -f $(TARGET)
