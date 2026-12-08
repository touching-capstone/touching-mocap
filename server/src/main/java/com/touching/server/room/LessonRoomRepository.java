package com.touching.server.room;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 레슨 방을 DB에서 읽고 쓰는 곳 */
public interface LessonRoomRepository extends JpaRepository<LessonRoom, String> {
    List<LessonRoom> findByOwnerIdOrderByCreatedAtDesc(Long ownerId);
}
