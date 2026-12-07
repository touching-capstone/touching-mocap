package com.touching.server.lesson;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import java.time.Instant;

/**
 * 체크포인트: 강사가 "시작"을 누른 때부터 "정지"를 누른 때까지. 수업 기록의 구간만 가리킨다 (자세를 복사하지 않는다).
 * 시각은 강사 노트북의 수업 시계 기준 (수업 시작부터 몇 초).
 */
@Entity
@Table(name = "lesson_checkpoint", uniqueConstraints = @UniqueConstraint(columnNames = {"lessonId", "seqNo"}))
public class LessonCheckpoint {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false)
    private Long lessonId;

    /** 수업 안에서 1부터 */
    @Column(nullable = false)
    private int seqNo;

    @Column(nullable = false)
    private float startSec;

    @Column(nullable = false)
    private float endSec;

    @Column(nullable = false)
    private Instant createdAt;

    protected LessonCheckpoint() {
    }

    public LessonCheckpoint(Long lessonId, int number) {
        this.lessonId = lessonId;
        this.seqNo = number;
        this.createdAt = Instant.now();
    }

    public void range(float startSec, float endSec) {
        this.startSec = startSec;
        this.endSec = endSec;
    }

    public Long getId() { return id; }
    public Long getLessonId() { return lessonId; }
    public int getNumber() { return seqNo; }
    public float getStartSec() { return startSec; }
    public float getEndSec() { return endSec; }
    public Instant getCreatedAt() { return createdAt; }
}
