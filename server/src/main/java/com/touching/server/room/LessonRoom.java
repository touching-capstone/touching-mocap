package com.touching.server.room;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.Table;
import java.time.Instant;

/**
 * 레슨 방 하나 (#48). 강사가 만들면 6자리 방 코드가 생기고, 학생은 그 코드로 들어온다.
 * LiveKit 방 이름 = "lesson-" + 방 코드.
 */
@Entity
@Table(name = "lesson_room", indexes = @Index(columnList = "ownerId"))
public class LessonRoom {

    @Id
    @Column(length = 6)
    private String code;

    /** 방을 만든 계정 = 강사 */
    @Column(nullable = false)
    private Long ownerId;

    @Column(nullable = false)
    private Instant createdAt;

    protected LessonRoom() {
    }

    public LessonRoom(String code, Long ownerId) {
        this.code = code;
        this.ownerId = ownerId;
        this.createdAt = Instant.now();
    }

    public String getCode() { return code; }
    public Long getOwnerId() { return ownerId; }
    public Instant getCreatedAt() { return createdAt; }

    /** LiveKit 안의 방 이름 */
    public String liveKitRoom() { return "lesson-" + code; }
}
