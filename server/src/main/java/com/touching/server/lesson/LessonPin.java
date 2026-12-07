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
 * 핀: 체크포인트 안의 한 순간에 강사가 수강생의 관절을 잡아 옮겨 보여 준 "바른 자세". 옮긴 관절만 담는다.
 * joints = 관절 번호(Joints17, 0~16)를 쉼표로, xyz = 그 관절들의 x,y,z(미터)를 같은 순서로 쉼표로.
 */
@Entity
@Table(name = "lesson_pin", indexes = @Index(columnList = "checkpointId"))
public class LessonPin {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false)
    private Long checkpointId;

    /** 체크포인트 시작부터 몇 초 */
    @Column(nullable = false)
    private float atSec;

    @Column(nullable = false, length = 80)
    private String joints;

    @Column(nullable = false, length = 1200)
    private String xyz;

    @Column(nullable = false)
    private Instant updatedAt;

    protected LessonPin() {
    }

    public LessonPin(Long checkpointId, float atSec) {
        this.checkpointId = checkpointId;
        this.atSec = atSec;
    }

    public void set(float atSec, String joints, String xyz) {
        this.atSec = atSec;
        this.joints = joints;
        this.xyz = xyz;
        this.updatedAt = Instant.now();
    }

    public Long getId() { return id; }
    public Long getCheckpointId() { return checkpointId; }
    public float getAtSec() { return atSec; }
    public String getJoints() { return joints; }
    public String getXyz() { return xyz; }
}
