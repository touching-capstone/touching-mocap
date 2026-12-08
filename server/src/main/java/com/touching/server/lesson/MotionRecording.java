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
 * 수업 기록 파일 하나 (관절 좌표만, 영상 아님). 파일 자체는 DB가 아니라 디스크(touching.lesson.dir)에 두고 여기에는 목록만.
 * who = "teacher"(강사 동작) | "student"(수강생 동작). 둘 다 강사 노트북이 올린다 → 같은 수업 시계라 체크포인트 시각과 맞는다.
 */
@Entity
@Table(name = "motion_recording", uniqueConstraints = @UniqueConstraint(columnNames = {"lessonId", "who"}))
public class MotionRecording {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false)
    private Long lessonId;

    @Column(nullable = false, length = 10)
    private String who;

    /** 파일 크기 (바이트) */
    @Column(nullable = false)
    private long bytes;

    /** 파일 머리에 적힌 자세 형식 버전 (PoseCodec.Version) */
    @Column(nullable = false)
    private int poseVersion;

    /** 자세 칸 수 */
    @Column(nullable = false)
    private long frames;

    @Column(nullable = false)
    private Instant uploadedAt;

    protected MotionRecording() {
    }

    public MotionRecording(Long lessonId, String who) {
        this.lessonId = lessonId;
        this.who = who;
    }

    public void uploaded(long bytes, int poseVersion, long frames) {
        this.bytes = bytes;
        this.poseVersion = poseVersion;
        this.frames = frames;
        this.uploadedAt = Instant.now();
    }

    public Long getLessonId() { return lessonId; }
    public String getWho() { return who; }
    public long getBytes() { return bytes; }
    public int getPoseVersion() { return poseVersion; }
    public long getFrames() { return frames; }
    public Instant getUploadedAt() { return uploadedAt; }
}
