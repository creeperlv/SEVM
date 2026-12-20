# The C and C++ samples. This also works as a project of its own, as an example
# of how to add SEVM to yours.
cmake_minimum_required(VERSION 3.24)
project(embedding LANGUAGES C CXX)

if(NOT TARGET sevm_static)
  add_subdirectory(${CMAKE_CURRENT_SOURCE_DIR}/../.. sevm)
endif()

add_executable(embedding_c c/main.c)
target_link_libraries(embedding_c PRIVATE sevm_static)

add_executable(embedding_cpp cpp/main.cpp)
target_link_libraries(embedding_cpp PRIVATE sevm_static sevm_cpp)
