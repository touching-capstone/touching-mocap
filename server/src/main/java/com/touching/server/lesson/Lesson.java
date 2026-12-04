package com.touching.server.lesson;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.Table;
import java.time.Instant;

/**
 * 수업 한 번 (결정 0023). 방(lesson_room)은 계속 쓰는 "교실"이고, 수업은 그 방에서 한 번 시작해서 끝낸 것.
 * 강사가 시작한다. 수업 기록(관절 좌표 파일) · 체크포인트 · 핀 · 연습 결과가 여기에 달린다.
 */
@Entity
@Table(name = "lesson", indexes = {@Index(columnList = "roomCode"), @Index(columnList = "teacherId")})
public class Lesson {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false, length = 6)
    private String roomCode;

    /** 수업을 시작한 계정 = 그 방의 강사 */
    @Column(nullable = false)
    private Long teacherId;

    @Column(nullable = false, length = 60)
    private String title;

    @Column(nullable = false)
    private Instant startedAt;

    /** 끝나지 않았으면 null */
    private Instant endedAt;

    protected Lesson() {
    }

    public Lesson(String roomCode, Long teacherId, String title) {
        this.roomCode = roomCode;
        this.teacherId = teacherId;
        this.title = title;
        this.startedAt = Instant.now();
    }

    public void end() { if (endedAt == null) endedAt = Instant.now(); }

    public Long getId() { return id; }
    public String getRoomCode() { return roomCode; }
    public Long getTeacherId() { return teacherId; }
    public String getTitle() { return title; }
    public Instant getStartedAt() { return startedAt; }
    public Instant getEndedAt() { return endedAt; }
}
